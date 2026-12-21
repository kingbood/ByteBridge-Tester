namespace ByteBridge;

// Exercise the shipping placement and borderless code in an isolated
// WinForms host. No sensor, WebView or stress workload is required.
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
                using var prompt=ExitPrompt();
                if(prompt.CancelButton?.DialogResult!=DialogResult.Cancel||prompt.AcceptButton!=prompt.CancelButton)
                    throw new Exception("close defaults to continuing");
                string config=Path.Combine(Path.GetTempPath(),Path.GetRandomFileName());
                try{
                    window.SavePlacement(config);
                    window.Bounds=new Rectangle(50,40,360,260);
                    window.LoadPlacement(config);
                    if(window.Bounds!=original)throw new Exception("placement round trip");
                    File.WriteAllText(config,"{");
                    window.LoadPlacement(config);
                    if(window.Bounds!=original)throw new Exception("broken settings");
                    if(!screen.WorkingArea.Contains(window.Fit(screen.WorkingArea,new Rectangle(-9999,-9999,500,300))))
                        throw new Exception("lost monitor");
                    if(Environment.GetEnvironmentVariable("BB_WINDOW_CHECK")=="1"){
                        window.StartPosition=FormStartPosition.Manual;
                        window.Show();
                        Application.DoEvents();
                        if(!window.MaximizeBox||!window.MinimizeBox||!window.ControlBox||window.TopMost)
                            throw new Exception("system controls");
                        foreach(var expected in new[]{DialogResult.Cancel,DialogResult.OK}){
                            using var confirm=ExitPrompt();
                            confirm.Shown+=(_,_)=>{
                                var buttons=confirm.Controls[0].Controls[1].Controls.OfType<Button>();
                                buttons.Single(b=>b.DialogResult==expected).PerformClick();
                            };
                            if(confirm.ShowDialog(window)!=expected)throw new Exception("close confirmation");
                        }
                        Console.WriteLine("Both choices in the native close prompt passed");
                        window.Size=new Size(645,405);
                        window.Location=screen.WorkingArea.Location+new Size(15,15);
                        original=window.Bounds;
                        window.EnterScreen();
                        using var other=new Form();
                        other.Show();
                        Application.DoEvents();
                        if(window.TopMost||window.priorWindow==null||window.Bounds!=screen.Bounds)
                            throw new Exception("focus loss resized window");
                        other.Close();
                        window.RestoreWindow();
                        if(window.Bounds!=original)throw new Exception("lost position");
                        window.WindowState=FormWindowState.Maximized;
                        window.EnterScreen();
                        window.RestoreWindow();
                        if(window.WindowState!=FormWindowState.Maximized)throw new Exception("maximized restore");
                        window.WindowState=FormWindowState.Normal;
                        window.EnterScreen();
                        window.WindowState=FormWindowState.Minimized;
                        window.RestoreWindow();
                        if(window.WindowState!=FormWindowState.Minimized)throw new Exception("forced focus");
                        window.WindowState=FormWindowState.Normal;
                        Application.DoEvents();
                        if(window.priorWindow!=null||window.FormBorderStyle!=FormBorderStyle.Sizable)
                            throw new Exception("restore after minimization");
                        window.Close();
                        Console.WriteLine("Native move/resize, maximize, borderless, second window, minimize and restore passed");
                    }
                }finally{File.Delete(config);}
            } catch(Exception ex){error=ex;}
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if(error!=null)throw new Exception("Flow window",error);
        Console.WriteLine("Flow WinForms monitor bounds, hidden guard and restoration passed");
    }
}
