namespace ByteBridge;
internal sealed unsafe partial class DirectXStress {
    internal static readonly string EvidenceRoot=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ByteBridge","Hardware Tester","Logs","DirectX");
    internal static uint[] CopyPixels(byte* pixels,uint stride,int Width=640,int Height=360) {
        var copy=new uint[Width*Height];
        for(int y=0;y<Height;y++)
            new ReadOnlySpan<uint>(pixels+y*stride,Width).CopyTo(copy.AsSpan(y*Width,Width));
        return copy;
    }
    static string Explain(Rule r)=>r switch{
        Rule.Ok=>"правила соблюдены",
        Rule.Background=>"не совпал код фона",
        Rule.MissingMesh=>"вместо поверхности получен фон",
        Rule.Tag=>"не совпал код точки",
        Rule.Outside=>"поверхность за границей модели",
        Rule.Depth=>"вместо ближней видна дальняя сторона",
        Rule.Channel=>"нулевой канал цвета поверхности",
        _=>throw new ArgumentOutOfRangeException()
    };
    static string ColorText(uint pixel)=>$"#{pixel&255:X2}{(pixel>>8)&255:X2}{(pixel>>16)&255:X2} · метка {pixel>>24:X2}";
    internal static void RecordFailure(Report r,uint scene,Comparison c,uint[]? a,uint[]? b,string root) {
        int Width=r.Plan.Width,Height=r.Plan.Height;
        int x=c.First%Width,y=c.First/Width;
        int radius2=RadiusSquared(2*x+1-Width,2*y+1-Height,Height);
        uint code=Reference(scene,(uint)x,(uint)y);
        var values=r.Results;
        values["dxErrors"]=c.Errors;
        values["dxPairMismatch"]=c.Different;
        values["dxRuleMismatch"]=c.InvalidEither;
        values["dxInvalidA"]=c.InvalidA;values["dxInvalidB"]=c.InvalidB;
        values["dxSceneId"]=scene;values["dxX"]=x;values["dxY"]=y;
        string why=c.Different==0?"Кадры одинаковы, нарушено правило проверки":
            c.InvalidEither==0?"Два кадра различаются":"Кадры различаются и нарушено правило проверки";
        r.Field("Direct3D · первое расхождение",$"Пара {values.GetValueOrDefault("dxFrames")}, точка ({x}, {y})");
        r.Field("DX · проверка",why);
        r.Field("DX · кадр A",ColorText(c.PixelA)+" · "+Explain(c.RuleA));
        r.Field("DX · кадр B",ColorText(c.PixelB)+" · "+Explain(c.RuleB));
        var surface=$"метка {(code>>24)|128:X2} или {(code>>24)|192:X2}, каналы RGB больше нуля. Точный цвет меняется при расчёте шейдера";
        r.Field("DX · ожидание",radius2<90*90||radius2>310*310?"Фон "+ColorText(code):
            radius2>=180*180&&radius2<=226*226?$"Ближняя поверхность, метка {(code>>24)|192:X2}. Каналы RGB больше нуля. Точного эталона RGB нет.":
            $"Фон {ColorText(code)} или поверхность, {surface}.");
        // Capture failure must never turn a detected fault into a pass.
        r.Errors+=c.Errors;
        try{
            if(a==null||b==null)throw new IOException();
            string id=Guid.NewGuid().ToString("N");
            var directory=Path.Combine(root,id);
            Directory.CreateDirectory(directory);
            WriteBitmap(Path.Combine(directory,"A.bmp"),a,Width,Height);
            WriteBitmap(Path.Combine(directory,"B.bmp"),b,Width,Height);
            WriteBitmap(Path.Combine(directory,"point.bmp"),a,Width,Height,x,y);
            r.Field("DX · снимки",id);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or OutOfMemoryException or System.Security.SecurityException){
            r.Field("DX · сохранение","Снимки недоступны. Сохраните JSON и проверьте свободное место.");
        }
        throw new Stop($"Direct3D 11 · {why}. Нагрузка снята. Причина требует диагностики. Не повторяйте нагрузку.",true);
    }
    // Top-down 32-bit BI_RGB. RGB is visible; the reserved byte retains the
    // renderer's metadata. Mark only a third copy, keeping the suspect pixel.
    static void WriteBitmap(string path,uint[] data,int Width,int Height,int x=-1,int y=-1){
        using var output=new BinaryWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write));
        output.Write((ushort)0x4d42);output.Write(54+Width*Height*4);output.Write(0);output.Write(54);
        output.Write(40);output.Write(Width);output.Write(-Height);output.Write((ushort)1);output.Write((ushort)32);
        output.Write(0);output.Write(Width*Height*4);
        for(int k=0;k<4;k++)output.Write(0);
        for(int i=0;i<data.Length;i++){
            uint v=data[i];
            if(x>=0){
                int dx=Math.Abs(i%Width-x),dy=Math.Abs(i/Width-y);
                int max=Math.Max(dx,dy);
                if(max==10||max==11||(max>=3&&max<24&&Math.Min(dx,dy)==0))v=0xff0000ff;
                else if(max==9||max==12)v=0xffffffff;
            }
            output.Write((v&0xff00ff00u)|((v&255)<<16)|((v>>16)&255));
        }
    }
}
