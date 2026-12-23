using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ByteBridge;

// The ordinary stress mutex remains exclusive across applications. A single
// dedicated thread owns it for this run, including rests and child cleanup.
// A worker may join only after a private handshake with this copy of the app.
internal sealed class ProRunGuard : IDisposable {
    const string Gate=@"Local\ByteBridge.Tester.Stress.v2";
    readonly ManualResetEventSlim release=new(false);
    readonly TaskCompletionSource acquired=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Thread owner;
    ProRunGuard(){
        owner=new Thread(Hold){IsBackground=true,Name="ByteBridge local session"};
        owner.Start();
    }
    void Hold(){
        try{
            using var mutex=new Mutex(false,Gate);
            try{
                if(!mutex.WaitOne(2500))throw new Stop("Другая проверка уже идёт.");
            }catch(AbandonedMutexException){}
            try{acquired.TrySetResult();release.Wait();}
            finally{mutex.ReleaseMutex();}
        }catch(Exception e){acquired.TrySetException(e);}
    }
    public static async Task<ProRunGuard> Enter(CancellationToken token){
        var guard=new ProRunGuard();
        try{await guard.acquired.Task.WaitAsync(token).ConfigureAwait(false);return guard;}
        catch{guard.Dispose();throw;}
    }
    public void Dispose(){release.Set();owner.Join();release.Dispose();}

    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint id);
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint id);
    static string Name(string token)=>"ByteBridge.Pro."+token;
    public static string Ticket()=>Environment.ProcessId+"-"+Guid.NewGuid().ToString("N");
    public static NamedPipeServerStream Channel(string ticket)=>new(Name(ticket),PipeDirection.Out,1,
        PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);

    public static async Task Admit(NamedPipeServerStream pipe,Process child,CancellationToken cancel){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        try{
            await pipe.WaitForConnectionAsync(limit.Token).ConfigureAwait(false);
            if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out var id)||id!=child.Id||child.HasExited)
                throw new Stop("Не удалось подтвердить процесс проверки.");
            await pipe.WriteAsync(new byte[]{1},limit.Token).ConfigureAwait(false);
            await pipe.FlushAsync(limit.Token).ConfigureAwait(false);
        }catch(OperationCanceledException) when(!cancel.IsCancellationRequested){
            throw new Stop("Процесс не подтвердил участие в группе.");
        }
    }
    public static bool Join(string ticket){
        try{
            var fields=ticket.Split('-');
            if(fields.Length!=2||!int.TryParse(fields[0],out int id)||id<=0||!Guid.TryParseExact(fields[1],"N",out _))return false;
            using var pipe=new NamedPipeClientStream(".",Name(ticket),PipeDirection.In,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            pipe.Connect(5000);
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out var pid)||pid!=id)return false;
            using var parent=Process.GetProcessById(id);
            if(!string.Equals(parent.MainModule?.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return false;
            using var timeout=new CancellationTokenSource(5000);
            var ack=new byte[1];
            return pipe.ReadAsync(ack.AsMemory(),timeout.Token).AsTask().GetAwaiter().GetResult()==1&&ack[0]==1;
        }catch(Exception){return false;}
    }
}
