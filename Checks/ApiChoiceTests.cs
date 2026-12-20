using ByteBridge;
using System.Text.Json;

static class ApiChoiceTests {
    public static void Run(){
        var dual=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=1};
        if(!dual.Valid()||Wire.Json(dual).Contains("singleApi"))throw new Exception("Legacy dual plan changed");
        foreach(var name in new[]{"OpenGL","DirectX 11"}){
            var solo=dual with{SingleApi=name};
            if(!solo.Valid()||JsonSerializer.Deserialize<Plan>(Wire.Json(solo),Wire.Opt)!=solo)
                throw new Exception("Invalid solo roundtrip");
            foreach(var bad in new[]{solo with{Flow99=false},solo with{Seconds=600},solo with{Seconds=1200},
                    solo with{Combined=true},solo with{Kind="cpu"},solo with{Write=true},solo with{Scenario=true},
                    solo with{SingleApi="OpenCL"},solo with{SingleApi=""},solo with{RenderWidth=640}})
                if(bad.Valid())throw new Exception("API permitted on unsupported plan");
        }
        Console.WriteLine("Sequential default and single API plan validation passed");
    }
}
