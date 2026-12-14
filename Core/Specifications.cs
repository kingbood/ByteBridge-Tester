using System.Text.RegularExpressions;
namespace ByteBridge;

// Reference desktop configurations only. Never assign these to a measured field.
public static class Specifications {
    public static (string Memory,int? MaxC)? Nvidia(string name) {
        string key=Regex.Replace(name.Trim().ToUpperInvariant(),@"\s+"," ").Replace("NVIDIA ","").Replace("GEFORCE ","");
        return key switch {
            "GTX 750 TI"=>("GDDR5",null),
            "GTX 780"=>("GDDR5",95),
            "GTX 1660 SUPER"=>("GDDR6",null),
            "RTX 3060"=>("GDDR6",93),
            "RTX 3060 TI"=>("GDDR6 или GDDR6X",93),
            "RTX 3080" or "RTX 3080 TI"=>("GDDR6X",93),
            "RTX 4070"=>("GDDR6 или GDDR6X",90),
            "RTX 4070 SUPER" or "RTX 4070 TI" or "RTX 4070 TI SUPER" or "RTX 4090"=>("GDDR6X",90),
            "RTX 5060"=>("GDDR7",89),
            "RTX 5060 TI"=>("GDDR7",87),
            "RTX 5070"=>("GDDR7",85),
            "RTX 5070 TI" or "RTX 5080"=>("GDDR7",88),
            "RTX 5090"=>("GDDR7",90),
            _=>null
        };
    }
}
