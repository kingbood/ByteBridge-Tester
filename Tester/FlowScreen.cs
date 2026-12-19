namespace ByteBridge;

// A borderless window on the tester's current monitor. Never grab focus from
// another program, use TopMost, change the display mode, or stop the worker
// when the operator chooses to leave the full screen view.
sealed partial class MainForm {
    bool flowAvailable;
    (FormWindowState state, FormBorderStyle border, Rectangle bounds)? priorWindow;

    void ShowFlow(bool active) {
        if(!active){RestoreWindow();return;}
        if(priorWindow.HasValue)return;
        if(!flowAvailable || !busy || worker==null || IsDisposed || Disposing || !Visible ||
           WindowState==FormWindowState.Minimized || ActiveForm!=this){
            Send(new{type="flowClose"});
            return;
        }
        EnterScreen();
    }
    void EnterScreen(){
        var monitor=Screen.FromControl(this);
        priorWindow=(WindowState,FormBorderStyle,WindowState==FormWindowState.Normal?Bounds:RestoreBounds);
        WindowState=FormWindowState.Normal;
        FormBorderStyle=FormBorderStyle.None;
        Bounds=monitor.Bounds;
    }

    void RestoreWindow(){
        if(priorWindow is not {} saved)return;
        priorWindow=null;
        if(IsDisposed||Disposing||updateCancel.IsCancellationRequested)return;
        bool minimized=WindowState==FormWindowState.Minimized;
        FormBorderStyle=saved.border;
        var target=saved.bounds;
        if(!Screen.AllScreens.Any(s=>s.WorkingArea.IntersectsWith(target)))
            target.Location=Screen.FromControl(this).WorkingArea.Location;
        Bounds=target;
        if(!minimized)WindowState=saved.state;
    }

    protected override void OnDeactivate(EventArgs e) {
        base.OnDeactivate(e);
        // Keep the normal window available after Alt+Tab. Do not steal focus
        // or keep re-opening the overlay on subsequent checked frames.
        if(priorWindow.HasValue && IsHandleCreated && !Disposing && !IsDisposed)
            BeginInvoke((Action)(()=>{
                if(ActiveForm==this || !priorWindow.HasValue || IsDisposed || Disposing)return;
                RestoreWindow();
                Send(new{type="flowClose"});
            }));
    }
}
