using ByteBridge;
using System.Diagnostics;
// Exercise Windows DPAPI across two distinct processes. No hardware workloads.
if(args.Length==1){
    var saved=ProgressStore.Read<TestProgress>(args[0])??throw new InvalidDataException();
    var report=new Report(new Plan("gpu",1200){Level=1,GpuMode=1,RenderWidth=640});
    saved.Apply(report,"fixture",DateTimeOffset.UtcNow);
    if(report.Passes!=16||report.Elapsed!=120||report.Results["resumeCount"]!=1)throw new InvalidDataException();
    return;
}
string scope=Guid.NewGuid().ToString("N");
try{
    var t=DateTimeOffset.UtcNow;
    var plan=new Plan("gpu",1200){Level=1,GpuMode=1,RenderWidth=640};
    var state=new TestProgress(plan,"fixture",t.AddMinutes(-3),t,120,16,new(),[new Sample(120,"stress",48)],null);
    if(!ProgressStore.Write(scope,state)||!ProgressStore.Write(scope,state))throw new IOException();
    using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,scope){UseShellExecute=false})!;
    if(!child.WaitForExit(20000)||child.ExitCode!=0)throw new Exception("Recovery failed");
}finally{ProgressStore.Clear(scope);}
if(ProgressStore.Read<TestProgress>(scope)!=null)throw new Exception("Cleanup failed");
Console.WriteLine("Windows encrypted checkpoint survived process restart");
