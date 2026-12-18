using ByteBridge;
foreach(var (installed,error,elevated,expected) in new (bool?,int,bool,string)[]{
 (true,5,false,"denied"),(true,5,true,"restricted"),(true,0,false,"open"),
 (true,2,false,"inactive"),(false,2,false,"missing"),(null,2,false,"unknown"),
 (true,32,false,"occupied"),(true,123,false,"unknown")}){
    if(SensorAccess.Classify(installed,error,elevated)!=expected)throw new Exception("Sensor access classification");
}
if(OperatingSystem.IsWindows())Console.WriteLine("Sensor access: "+SensorAccess.Check(null));
var folder=Directory.CreateTempSubdirectory();
var path=Path.Combine(folder.FullName,"PawnIO_setup.exe");
try{
    await PawnPackage.Download(path,CancellationToken.None);
    if(OperatingSystem.IsWindows()){
        using var file=File.OpenRead(path);
        PawnPackage.Verify(file);
        Console.WriteLine("Windows Authenticode passed");
    }
    using(var changed=File.OpenWrite(path))changed.WriteByte(0);
    using var invalid=File.OpenRead(path);
    try{PawnPackage.Verify(invalid);throw new Exception("Corrupt package accepted");}
    catch(InvalidDataException){Console.WriteLine("Pinned download passed, tampered installer rejected. No installation.");}
}finally{File.Delete(path);folder.Delete();}
