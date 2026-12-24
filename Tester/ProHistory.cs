using System.Text.Json;

namespace ByteBridge;

internal readonly record struct ProSpan(double Start,double End);
internal sealed class ProActivity {
    readonly List<ProSpan> spans=[];
    double? previous;
    double origin;
    double? clock,windowStart,windowEnd;
    public ProSpan[] Windows=>windowStart is double a&&windowEnd is double b&&b>a?[new(a,b)]:[];
    public void Anchor(double epoch,double warmup,int seconds){
        if(clock!=null||!double.IsFinite(epoch)||epoch<0||!double.IsFinite(warmup)||warmup<0)return;
        clock=epoch;
        windowStart=Math.Round(epoch+warmup,3);
        plannedEnd=Math.Round(epoch+warmup+seconds,3);
    }
    double plannedEnd;
    bool active;
    public double Total{get;private set;}
    // Keep spans in worker time. The earliest observed delivery offset is
    // the tightest upper bound on the worker epoch. Move both ends together.
    public ProSpan[] Intervals=>spans.Select(s=>new ProSpan(
        Math.Round(origin+s.Start,3),Math.Round(origin+s.End,3))).ToArray();
    public void Observe(Sample point,double at){
        if(!double.IsFinite(point.Sec)||point.Sec<0||!double.IsFinite(at)||at<0)return;
        if(previous is double last&&point.Sec<last)return;
        double offset=Math.Max(0,at-point.Sec);
        origin=clock??(previous==null?offset:Math.Min(origin,offset));
        // A telemetry interruption reduces confirmed time only. Never count
        // engine time beyond the latest real packet or the timed window.
        if(clock!=null)windowEnd=Math.Min(plannedEnd,Math.Round(origin+point.Sec,3));
        bool measured=!point.GpuTelemetryGap&&point.Phase is "stress" or "render" or "vram" or "warmVram" or
            "compute" or "bench" or "fill" or "verify" or "ramp";
        if(active&&measured&&previous is double prev&&point.Sec-prev is >0 and <=3){
            var start=Math.Round(prev,3);
            var end=Math.Round(point.Sec,3);
            if(end>start){
                if(spans.Count>0&&spans[^1].End==start)spans[^1]=new(spans[^1].Start,end);
                else spans.Add(new(start,end));
                Total=Math.Round(Total+end-start,3);
            }
        }
        active=measured;previous=point.Sec;
    }
    public static double Common(IEnumerable<ProSpan[]> intervals){
        var all=intervals.ToArray();
        if(all.Length<2)return 0;
        var current=all[0].ToList();
        foreach(var next in all.Skip(1)){
            List<ProSpan> intersection=[];
            int i=0,j=0;
            while(i<current.Count&&j<next.Length){
                var a=current[i];var b=next[j];
                var start=Math.Max(a.Start,b.Start);var end=Math.Min(a.End,b.End);
                if(end>start)intersection.Add(new(start,end));
                if(a.End<=b.End)i++;else j++;
            }
            current=intersection;
        }
        return Math.Round(current.Sum(s=>s.End-s.Start),3);
    }
}

internal sealed class ProEntry(ProTask task,int group,int cycle,int repeat,int index){
    public readonly ProActivity Activity=new();
    public readonly DateTimeOffset Started=DateTimeOffset.UtcNow;
    public readonly int Index=index;
    public readonly ProTask Task=task;
    public string State="running",Reason="";
    public DateTimeOffset? Finished;
    public JsonElement? Report,LastSample,Counters;
    public string? Trace;
    public object Freeze()=>new{
        Task.Id,group,cycle,repeat,Task.Plan,Task.GraphicsKey,engine=Task.Plan.LocalGpu??Task.Plan.CpuWork??Task.Plan.LocalTask,
        state=State=="running"?"incomplete":State,reason=State=="running"?"Сохранено во время выполнения.":Reason,
        Started,Finished,activeSeconds=Activity.Total,intervals=Activity.Intervals,
        LastSample,Counters,Report,trace=Trace
    };
    public object Event(double elapsedSeconds)=>new{
        type="proTask",Task.Id,group,cycle,repeat,State,Reason,activeSeconds=Activity.Total,
        duration=Task.Plan.Seconds,elapsedSeconds
    };
}

// Full per-worker packets can be many MiB. Keep only the summary in the host,
// with separate files until the final portable JSON has been assembled.
internal sealed class ProHistory(string directory,string sessionId){
    readonly string path=Path.Combine(directory,"pro-"+sessionId+".json");
    static void Atomic(string destination,Action<Utf8JsonWriter> write)=>AtomicFile(destination,file=>{
        using var writer=new Utf8JsonWriter(file);
        write(writer);
    });
    static void AtomicFile(string destination,Action<FileStream> write){
        var temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                write(file);
                file.Flush(true);
            }
            File.Move(temp,destination,true);
        }finally{try{File.Delete(temp);}catch(IOException){}}
    }
    internal (JsonElement Summary,string Trace) SaveReport(int index,JsonElement report){
        string trace="pro-"+sessionId+"-"+index+".part";
        Atomic(Path.Combine(directory,trace),writer=>report.WriteTo(writer));
        using var buffer=new MemoryStream();
        using(var writer=new Utf8JsonWriter(buffer)){
            writer.WriteStartObject();
            foreach(var field in report.EnumerateObject())
                if(field.Name is not ("samples" or "gpuRestSamples" or "gpuTelemetry" or "snapshot"))
                    field.WriteTo(writer);
            writer.WriteEndObject();
        }
        return (JsonSerializer.Deserialize<JsonElement>(buffer.GetBuffer().AsSpan(0,(int)buffer.Length)),trace);
    }
    static void PlainDirectory(string directory){
        for(var d=new DirectoryInfo(directory);d!=null;d=d.Parent)
            if((d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Недоступный путь к истории.");
    }
    // The only authority for file selection is the path already checked by the
    // host. No string from a checkpoint is ever passed to the filesystem.
    static string? ExpectedPart(JsonElement row,string id,int index){
        var name="pro-"+id+"-"+index+".part";
        return row.TryGetProperty("trace",out var trace)&&trace.ValueKind==JsonValueKind.String&&
            trace.ValueEquals(name)?name:null;
    }
    static byte[]? ReadPart(string directory,string? name,JsonElement row){
        if(name==null)return null;
        try{
            var source=Path.Combine(directory,name);
            if((File.GetAttributes(source)&FileAttributes.ReparsePoint)!=0)return null;
            using var file=File.OpenRead(source);
            // Worker messages have a limit of 32M UTF-16 characters.
            if(file.Length is 0 or >96_000_000)return null;
            var bytes=new byte[checked((int)file.Length)];
            file.ReadExactly(bytes);
            var reader=new Utf8JsonReader(bytes);
            if(!reader.Read()||reader.TokenType!=JsonTokenType.StartObject)return null;
            bool state=false;
            while(reader.Read()&&reader.TokenType==JsonTokenType.PropertyName){
                bool isState=reader.ValueTextEquals("state"u8);
                if(!reader.Read())return null;
                if(isState){
                    state=reader.TokenType==JsonTokenType.String;
                    if(state&&row.TryGetProperty("report",out var report)&&report.ValueKind==JsonValueKind.Object&&
                       report.TryGetProperty("state",out var value)&&value.ValueKind==JsonValueKind.String&&
                       reader.GetString()!=value.GetString())return null;
                }
                reader.Skip();
            }
            return state&&reader.TokenType==JsonTokenType.EndObject&&!reader.Read()?bytes:null;
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException){
            return null;
        }
    }
    static void WriteRow(Utf8JsonWriter writer,JsonElement row,byte[]? packet){
        writer.WriteStartObject();
        foreach(var item in row.EnumerateObject()){
            if(item.NameEquals("trace")||packet!=null&&item.NameEquals("report"))continue;
            item.WriteTo(writer);
        }
        if(packet!=null){
            writer.WritePropertyName("report");
            writer.WriteRawValue(packet,skipInputValidation:true);
        }
        writer.WriteEndObject();
        writer.Flush();
    }
    static bool IsCheckpoint(Stream file,string id){
        var header=new byte[32768];
        int size=file.ReadAtLeast(header,header.Length,throwOnEndOfStream:false);
        file.Position=0;
        var reader=new Utf8JsonReader(header.AsSpan(0,size),false,default);
        bool format=false,same=false,incomplete=false;
        while(reader.Read()){
            if(reader.TokenType!=JsonTokenType.PropertyName||reader.CurrentDepth!=1)continue;
            string key=reader.GetString()!;
            if(key is "suite" or "results")break;
            if(!reader.Read())break;
            if(reader.TokenType!=JsonTokenType.String)continue;
            switch(key){
                case "format":format=reader.ValueTextEquals("ByteBridge.pro.v1"u8);break;
                case "sessionId":same=reader.ValueTextEquals(id);break;
                case "state":incomplete=reader.ValueTextEquals("incomplete"u8);break;
                case "finished":incomplete=false;break;
            }
        }
        if(!format||!same)throw new InvalidDataException();
        return incomplete;
    }
    // Stream the envelope unchanged, replacing only individual result objects.
    // Keep at most one compact row and one worker packet, even for long queues.
    static void Reassemble(Stream input,Stream output,string directory,string id){
        var buffer=new byte[65536];
        int left=0,index=0;
        bool results=false;
        JsonReaderState state=default;
        while(true){
            int n=input.Read(buffer.AsSpan(left));
            int length=left+n,start=0;
            var reader=new Utf8JsonReader(buffer.AsSpan(0,length),n==0,state);
            while(true){
                var previous=reader;
                if(!reader.Read())break;
                if(reader.CurrentDepth==1&&reader.TokenType==JsonTokenType.PropertyName)
                    results=reader.ValueTextEquals("results"u8);
                if(!results||reader.CurrentDepth!=2||reader.TokenType!=JsonTokenType.StartObject)continue;
                int begin=(int)reader.TokenStartIndex;
                if(!JsonDocument.TryParseValue(ref reader,out var row)){reader=previous;break;}
                using(row){
                    output.Write(buffer.AsSpan(start,begin-start));
                    var name=ExpectedPart(row.RootElement,id,index++);
                    using var writer=new Utf8JsonWriter(output);
                    WriteRow(writer,row.RootElement,ReadPart(directory,name,row.RootElement));
                    start=(int)reader.BytesConsumed;
                }
            }
            int used=(int)reader.BytesConsumed;
            output.Write(buffer.AsSpan(start,used-start));
            left=length-used;
            if(n==0){if(left!=0)throw new InvalidDataException();return;}
            state=reader.CurrentState;
            if(left==buffer.Length){
                if(buffer.Length>=32*1024*1024)throw new InvalidDataException();
                Array.Resize(ref buffer,buffer.Length*2);
            }
            if(left>0)buffer.AsSpan(used,left).CopyTo(buffer);
        }
    }
    public static void Export(string trustedSource,string destination){
        var source=Path.GetFullPath(trustedSource);
        var target=Path.GetFullPath(destination);
        var folder=Path.GetDirectoryName(source)!;
        var outputFolder=Path.GetDirectoryName(target)!;
        var name=Path.GetFileName(source);
        if(name.Length!=41||!Guid.TryParseExact(name[4..^5],"N",out var guid)||
            name!="pro-"+guid.ToString("N")+".json")throw new InvalidDataException();
        PlainDirectory(folder);
        PlainDirectory(outputFolder);
        if((File.GetAttributes(source)&FileAttributes.ReparsePoint)!=0||
            StringComparer.OrdinalIgnoreCase.Equals(folder,outputFolder)||
            File.Exists(Path.Combine(outputFolder,name))||
            File.Exists(target)&&(File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0)
            throw new Stop("Сохраните копию вне папки истории.");
        using var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        var id=guid.ToString("N");
        bool checkpoint=IsCheckpoint(input,id);
        AtomicFile(target,output=>{
            if(checkpoint)Reassemble(input,output,folder,id);
            else input.CopyTo(output);
        });
    }
    internal void Save(JsonElement snapshot,bool final){
        Directory.CreateDirectory(directory);
        if(!final){Atomic(path,w=>snapshot.WriteTo(w));return;}
        List<string> parts=[];
        Atomic(path,writer=>{
            writer.WriteStartObject();
            foreach(var field in snapshot.EnumerateObject()){
                if(field.Name!="results"){field.WriteTo(writer);continue;}
                writer.WriteStartArray("results");
                int index=0;
                foreach(var row in field.Value.EnumerateArray()){
                    var name=ExpectedPart(row,sessionId,index++);
                    var packet=ReadPart(directory,name,row);
                    WriteRow(writer,row,packet);
                    if(name!=null&&packet!=null)parts.Add(Path.Combine(directory,name));
                }
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        });
        foreach(var file in parts){
            try{File.Delete(file);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        }
    }
}
