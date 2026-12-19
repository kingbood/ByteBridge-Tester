namespace ByteBridge;

// Isolated WinForms host for the shipping borderless transition. No WebView,
// device or desktop takeover. Input and focus gating are tested separately.
sealed partial class MainForm : Form {
    readonly CancellationTokenSource updateCancel=new();
    readonly bool busy=true;
    readonly object worker=new();
    bool refused;
    void Send(object message)=>refused=true;
    internal static void CheckTransition(){
        Exception? error=null;
        var thread=new Thread(()=>{
            try{
                using var window=new MainForm();
                using var lifetime=window.updateCancel;
                var screen=Screen.FromControl(window);
                window.Bounds=new Rectangle(screen.WorkingArea.Location,new Size(520,360));
                var original=window.Bounds;
                window.flowAvailable=true;
                window.ShowFlow(true);
                if(!window.refused||window.priorWindow is not null)throw new Exception("hidden form took focus");
                window.EnterScreen();
                if(window.FormBorderStyle!=FormBorderStyle.None||window.Bounds!=screen.Bounds||
                   window.TopMost||window.Visible)throw new Exception("borderless monitor bounds");
                window.ShowFlow(false);
                window.ShowFlow(false);
                if(window.priorWindow!=null||window.Bounds!=original||window.FormBorderStyle!=FormBorderStyle.Sizable)
                    throw new Exception("original window not restored");
            } catch(Exception ex){error=ex;}
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if(error!=null)throw new Exception("Flow window",error);
        Console.WriteLine("Flow WinForms monitor bounds, hidden guard and restoration passed");
    }
}
