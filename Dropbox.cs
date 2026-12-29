using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
namespace GameSaveCloud;

internal record CloudFile(byte[] Bytes,string Revision);
internal interface ICloud
{
    Task<CloudFile?> Read(string path);
    Task<string> Write(string path,byte[] bytes,string? expectedRevision);
}
internal sealed class Dropbox : ICloud
{
    static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromMinutes(3)};
    readonly Settings settings;
    string access=""; DateTime until;
    internal Dropbox(Settings s){settings=s;}
    static string B64(byte[] b)=>Convert.ToBase64String(b).TrimEnd('=').Replace('+','-').Replace('/','_');
    internal static (string Url,string Verifier) Authorize(string key)
    {
        if(string.IsNullOrWhiteSpace(key)||!key.All(char.IsAsciiLetterOrDigit))throw new IOException("Introduce la App key de Dropbox (no el secreto).");
        string verifier=B64(RandomNumberGenerator.GetBytes(48));
        string challenge=B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return ("https://www.dropbox.com/oauth2/authorize?client_id="+Uri.EscapeDataString(key)+"&response_type=code&token_access_type=offline&code_challenge_method=S256&code_challenge="+challenge,verifier);
    }
    static async Task<JsonDocument> Token(Dictionary<string,string> fields)
    {
        using var r=await Http.PostAsync("https://api.dropboxapi.com/oauth2/token",new FormUrlEncodedContent(fields));
        if(!r.IsSuccessStatusCode)throw new IOException("Dropbox rechazó la autorización. Comprueba el código, la clave y los permisos.");
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync());
    }
    internal async Task Connect(string key,string code,string verifier)
    {
        using var t=await Token(new(){["client_id"]=key,["grant_type"]="authorization_code",["code"]=code.Trim(),["code_verifier"]=verifier});
        string refresh=t.RootElement.GetProperty("refresh_token").GetString()??throw new IOException("Dropbox no entregó autorización permanente.");
        access=t.RootElement.GetProperty("access_token").GetString()!;until=DateTime.UtcNow.AddSeconds(t.RootElement.GetProperty("expires_in").GetInt32()-60);
        var (id,name)=await Identity();
        settings.AppKey=key;settings.ProtectedToken=Secrets.Protect(refresh);settings.Account=id;settings.AccountName=name;Store.Save(settings);
    }
    async Task<string> Access()
    {
        if(access.Length>0&&DateTime.UtcNow<until)return access;
        if(settings.ProtectedToken.Length==0)throw new IOException("Conecta Dropbox en Ajustes.");
        using var t=await Token(new(){["client_id"]=settings.AppKey,["grant_type"]="refresh_token",["refresh_token"]=Secrets.Unprotect(settings.ProtectedToken)});
        access=t.RootElement.GetProperty("access_token").GetString()!;until=DateTime.UtcNow.AddSeconds(t.RootElement.GetProperty("expires_in").GetInt32()-60);return access;
    }
    async Task<HttpRequestMessage> Request(string url){var req=new HttpRequestMessage(HttpMethod.Post,url);req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",await Access());return req;}
    internal async Task<(string Id,string Name)> Identity()
    {
        using var req=await Request("https://api.dropboxapi.com/2/users/get_current_account");
        using var r=await Http.SendAsync(req);if(!r.IsSuccessStatusCode)throw new IOException("No se pudo identificar la cuenta de Dropbox. Revisa account_info.read.");
        using var j=JsonDocument.Parse(await r.Content.ReadAsStringAsync());return(j.RootElement.GetProperty("account_id").GetString()!,j.RootElement.GetProperty("name").GetProperty("display_name").GetString()!);
    }
    internal async Task Check(){var (id,_)=await Identity();if(id!=settings.Account)throw new IOException("La cuenta de Dropbox no coincide.");}
    internal async Task Register(GameEntry game)
    {
        string path="/device-"+game.Id+"-"+settings.DeviceId+".json";
        var old=await Read(path);byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(new DeviceRecord(settings.DeviceId,settings.Device,"Windows",game.Folder,DateTime.UtcNow));
        await Write(path,bytes,old?.Revision);
    }
    internal async Task<List<DeviceRecord>> Devices(GameEntry game)
    {
        var result=new List<DeviceRecord>();string prefix="/device-"+game.Id+"-";string? cursor=null;
        for(int page=0;page<20;page++)
        {
            using var req=await Request("https://api.dropboxapi.com/2/files/list_folder"+(cursor==null?"":"/continue"));
            string data=cursor==null?JsonSerializer.Serialize(new{path="",recursive=false,limit=500}):JsonSerializer.Serialize(new{cursor});
            req.Content=new StringContent(data,Encoding.UTF8,"application/json");using var r=await Http.SendAsync(req);
            if(!r.IsSuccessStatusCode)throw new IOException("No se pudo consultar los dispositivos de Dropbox.");
            using var j=JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            foreach(var e in j.RootElement.GetProperty("entries").EnumerateArray())
            {
                if(!e.TryGetProperty("path_lower",out var p))continue;string path=p.GetString()??"";
                if(!path.StartsWith(prefix,StringComparison.Ordinal)||!path.EndsWith(".json")||path.Length!=prefix.Length+32+5)continue;
                var f=await Read(path);if(f!=null&&f.Bytes.Length<65536){var record=JsonSerializer.Deserialize<DeviceRecord>(f.Bytes);if(record!=null)result.Add(record);}
            }
            if(!j.RootElement.GetProperty("has_more").GetBoolean())break;cursor=j.RootElement.GetProperty("cursor").GetString();
        }
        return result;
    }
    public async Task<CloudFile?> Read(string path)
    {
        using var req=await Request("https://content.dropboxapi.com/2/files/download");
        req.Headers.TryAddWithoutValidation("Dropbox-API-Arg",JsonSerializer.Serialize(new{path}));
        using var r=await Http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead);
        if(r.StatusCode==HttpStatusCode.Conflict){using var err=JsonDocument.Parse(await r.Content.ReadAsStringAsync());if(err.RootElement.TryGetProperty("error_summary",out var e)&&e.GetString()?.StartsWith("path/not_found/")==true)return null;throw new IOException("Dropbox no pudo leer el archivo (conflicto o acceso).");}
        if(!r.IsSuccessStatusCode)throw new IOException("Dropbox: error de descarga "+(int)r.StatusCode);
        using var md=JsonDocument.Parse(r.Headers.GetValues("Dropbox-API-Result").Single());
        var rev=md.RootElement.GetProperty("rev").GetString()!;
        if(r.Content.Headers.ContentLength>SaveEngine.MaxBytes)throw new IOException("Archivo remoto demasiado grande.");
        using var stream=await r.Content.ReadAsStreamAsync();using var buf=new MemoryStream();byte[] b=new byte[65536];int n;while((n=await stream.ReadAsync(b))>0){if(buf.Length+n>SaveEngine.MaxBytes)throw new IOException("Archivo remoto demasiado grande.");buf.Write(b,0,n);}return new(buf.ToArray(),rev);
    }
    public async Task<string> Write(string path,byte[] bytes,string? expectedRevision)
    {
        if(bytes.LongLength>SaveEngine.MaxBytes)throw new IOException("Copia demasiado grande.");
        using var req=await Request("https://content.dropboxapi.com/2/files/upload");
        object mode=expectedRevision==null?"add":new Dictionary<string,string>{{".tag","update"},{"update",expectedRevision}};
        req.Headers.TryAddWithoutValidation("Dropbox-API-Arg",JsonSerializer.Serialize(new{path,mode,autorename=false,strict_conflict=true,mute=true}));
        req.Content=new ByteArrayContent(bytes);req.Content.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");
        using var r=await Http.SendAsync(req);if(r.StatusCode==HttpStatusCode.Conflict)throw new IOException("Conflicto en Dropbox: otra sesión ha cambiado el archivo. No se ha sobrescrito.");
        if(!r.IsSuccessStatusCode)throw new IOException("Dropbox: error de subida "+(int)r.StatusCode);
        using var j=JsonDocument.Parse(await r.Content.ReadAsStringAsync());return j.RootElement.GetProperty("rev").GetString()!;
    }
}
internal record DeviceRecord(string Id,string Name,string Platform,string Folder,DateTime Utc);
