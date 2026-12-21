using System.Text.Json;

namespace ByteBridge;

// A display supplement only. The site keeps the original measurements for scoring.
// Five bytes per sample, shared with app/gpu-timeline.js. Preserve the actual
// millisecond clock, including context creation time, and both sensor channels.
internal static class GpuTimeline {
    static int Channel(JsonElement row,string key) =>
        row.TryGetProperty(key,out var item) && item.ValueKind==JsonValueKind.Number &&
        item.TryGetDouble(out var value) && value is >=0 and <=100
        ? (int)Math.Floor(value*10+.5) : 1023;

    public static string? Pack(JsonElement report) {
        if(!report.TryGetProperty("results",out var values)||
           !values.TryGetProperty("dualApi",out var dual)||dual.GetDouble()!=1||
           !report.TryGetProperty("glSamples",out var gl)||gl.ValueKind!=JsonValueKind.Array)
            return null;
        var bytes=new List<byte>();
        int stage=-1,previous=0;
        bool Append(JsonElement rows,bool openGl){
            foreach(var row in rows.EnumerateArray()){
                int code=(openGl,row.GetProperty("phase").GetString()) switch {
                    (false,"gpuWarmup")=>0,(false,"render")=>1,(true,"handoff")=>2,
                    (true,"gpuWarmup")=>3,(true,"render")=>4,_=>-1
                };
                if(code<0)continue;
                int at=(int)Math.Round(row.GetProperty("sec").GetDouble()*1000);
                int delta=stage<0?0:at-previous;
                if(delta is <0 or >65535||code<stage||code>stage+1||bytes.Count>=4800*5)return false;
                int temp=Channel(row,"temp"),load=Channel(row,"load");
                bool gap=row.TryGetProperty("gpuTelemetryGap",out var flag)&&flag.ValueKind==JsonValueKind.True;
                bytes.Add((byte)delta);
                bytes.Add((byte)(delta>>8));
                bytes.Add((byte)temp);
                bytes.Add((byte)load);
                bytes.Add((byte)((temp>>8)|((load>>8)<<2)|(code<<4)|(gap?128:0)));
                previous=at;stage=code;
            }
            return true;
        }
        if(!Append(report.GetProperty("samples"),false)||!Append(gl,true)||stage!=4)return null;
        return "1."+Convert.ToBase64String(bytes.ToArray());
    }
}
