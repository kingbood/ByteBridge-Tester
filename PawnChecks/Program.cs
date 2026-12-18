using ByteBridge;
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
