using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByteBridge;

// The response can only provide a version. No executable URL or command is accepted.
public static class ReleaseCheck {
    public static async Task<Version?> Latest(HttpClient http, Uri site) {
        try {
            if(site.Scheme!="https" && !site.IsLoopback)return null;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var request=new HttpRequestMessage(HttpMethod.Get,new Uri(site,"tester-release.json"));
            request.Headers.CacheControl=new(){NoCache=true};
            using var response=await http.SendAsync(request,timeout.Token);
            if(response.StatusCode!=HttpStatusCode.OK)return null;
            using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            string? version=doc.RootElement.GetProperty("version").GetString();
            if(version==null||!Regex.IsMatch(version,@"\A[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z"))return null;
            return Version.Parse(version);
        } catch(Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or IOException) {
            return null;
        }
    }
}
