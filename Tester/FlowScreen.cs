using System.Text.Json;

namespace ByteBridge;

// The worker owns both offscreen render targets. This window only presents
// a scaled preview. No display mode change, focus request or driver call.
sealed partial class MainForm {
    bool flowAvailable,wasMaximized,restoreOnShow;
    (FormWindowState state, FormBorderStyle border, Rectangle bounds)? priorWindow;
    sealed record Placement(int X,int Y,int Width,int Height,int Dpi,bool Maximized);

    void LimitWindow(Rectangle area,int dpi=0){
        double scale=(dpi==0?DeviceDpi:dpi)/96d;
        MinimumSize=new Size(Math.Min(area.Width,(int)(800*scale)),Math.Min(area.Height,(int)(610*scale)));
    }
    Rectangle Fit(Rectangle area,Rectangle rect) {
        int w=Math.Clamp(rect.Width,Math.Min(MinimumSize.Width,area.Width),area.Width);
        int h=Math.Clamp(rect.Height,Math.Min(MinimumSize.Height,area.Height),area.Height);
        return new Rectangle(Math.Clamp(rect.X,area.Left,area.Right-w),Math.Clamp(rect.Y,area.Top,area.Bottom-h),w,h);
    }
    void LoadPlacement(string file) {
        try {
            if(!File.Exists(file)||new FileInfo(file).Length>2048)return;
            var saved=JsonSerializer.Deserialize<Placement>(File.ReadAllText(file));
            if(saved is not {Width:>0 and <=65536,Height:>0 and <=65536,Dpi:>=48 and <=960})return;
            var rect=new Rectangle(saved.X,saved.Y,saved.Width,saved.Height);
            var area=Screen.FromRectangle(rect).WorkingArea;
            // Move first so DeviceDpi reflects the target monitor.
            Location=Fit(area,rect).Location;
            rect.Size=new Size((int)Math.Round(saved.Width*(double)DeviceDpi/saved.Dpi),
                               (int)Math.Round(saved.Height*(double)DeviceDpi/saved.Dpi));
            Bounds=Fit(area,rect);
            if(saved.Maximized)WindowState=FormWindowState.Maximized;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or ArgumentException){}
    }
    void SavePlacement(string file) {
        var rect=priorWindow?.bounds??(WindowState==FormWindowState.Normal?Bounds:RestoreBounds);
        if(rect.Width<=0||rect.Height<=0)return;
        var maximized=priorWindow.HasValue?priorWindow.Value.state==FormWindowState.Maximized:wasMaximized;
        var saved=new Placement(rect.X,rect.Y,rect.Width,rect.Height,DeviceDpi,maximized);
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file,JsonSerializer.Serialize(saved));
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }
    protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        if(WindowState==FormWindowState.Minimized)return;
        if(restoreOnShow){
            restoreOnShow=false;
            RestoreWindow();
        }
        if(!priorWindow.HasValue)wasMaximized=WindowState==FormWindowState.Maximized;
    }
    void ShowFlow(bool active) {
        if(!active)RestoreWindow();
        else if(!priorWindow.HasValue && flowAvailable && busy && worker!=null && !IsDisposed && !Disposing &&
                Visible && WindowState!=FormWindowState.Minimized && ActiveForm==this)
            EnterScreen();
        // The WebView changes its caption only on the host's acknowledgement.
        if(!IsDisposed&&!Disposing)Send(new{type="flowWindow",fullscreen=priorWindow.HasValue&&!restoreOnShow});
    }
    void EnterScreen(){
        var monitor=Screen.FromControl(this);
        priorWindow=(WindowState,FormBorderStyle,WindowState==FormWindowState.Normal?Bounds:RestoreBounds);
        WindowState=FormWindowState.Normal;
        FormBorderStyle=FormBorderStyle.None;
        Bounds=monitor.Bounds;
    }
    void RestoreWindow(){
        if(priorWindow is not {} saved||IsDisposed||Disposing||updateCancel.IsCancellationRequested)return;
        // Never pop a minimized window up when a worker finishes.
        if(WindowState==FormWindowState.Minimized){restoreOnShow=true;return;}
        priorWindow=null;
        WindowState=FormWindowState.Normal;
        FormBorderStyle=saved.border;
        Bounds=Fit(Screen.FromRectangle(saved.bounds).WorkingArea,saved.bounds);
        WindowState=saved.state;
    }

    // Only the explicit exit action is destructive. Esc, X and Enter all
    // return to the ongoing run. The modal message loop still drains IPC.
    internal static Form ExitPrompt(){
        var prompt=new Form{Text="ByteBridge Tester",ShowInTaskbar=false,ShowIcon=false,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,
            StartPosition=FormStartPosition.CenterParent,AutoScaleMode=AutoScaleMode.Dpi,
            AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(16)};
        var layout=new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        layout.Controls.Add(new Label{AutoSize=true,Margin=new Padding(4,4,4,16),
            Text="Проверка ещё не завершена.\r\nВы действительно хотите остановить тест и выйти?"});
        var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
        var keep=new Button{Text="Продолжить проверку",AutoSize=true,DialogResult=DialogResult.Cancel};
        var stop=new Button{Text="Остановить и выйти",AutoSize=true,DialogResult=DialogResult.OK};
        actions.Controls.AddRange([keep,stop]);
        layout.Controls.Add(actions);
        prompt.Controls.Add(layout);
        prompt.AcceptButton=prompt.CancelButton=keep;
        return prompt;
    }
}
