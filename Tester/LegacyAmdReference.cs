using System.IO.MemoryMappedFiles;
namespace ByteBridge;

internal static class LegacyAmdReference {
    // Read an existing local HWiNFO section only. Never open the legacy AMD driver.
    internal static double? Read() {
        try {
            using var map=MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2",MemoryMappedFileRights.Read);
            using var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
            if(view.Capacity is <44 or >8388608)return null;
            var data=new byte[(int)view.Capacity];
            var header=new byte[44];
            if(view.ReadArray(0,data,0,data.Length)!=data.Length ||
               view.ReadArray(0,header,0,44)!=44 || !data.AsSpan(0,44).SequenceEqual(header))return null;
            return LegacyAmdSnapshot.Parse(data,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {return null;}
    }
    internal static string Help()=>Read() is double t
        ? $"HWiNFO · показание CPU {t:0.0} °C, только для справки. Для защиты под нагрузкой нужен прямой датчик."
        : "Для наблюдения откройте датчики HWiNFO и включите Shared Memory Support. Прямой опрос этого поколения AMD отключён из-за риска зависания.";
}
