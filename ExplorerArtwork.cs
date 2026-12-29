using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameSaveCloud;

internal static class ExplorerArtwork
{
    static readonly HttpClient http=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(12)};
    static readonly SemaphoreSlim gate=new(2);
    internal static string Id(CatalogGame game)=>"explorer-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(game.Name.Trim().ToUpperInvariant()+"|"+game.SteamId))).ToLowerInvariant();
    internal static string ManualId(CatalogGame game)=>Id(game)+"-manual";
    internal static BitmapSource? Manual(CatalogGame game)=>Artwork.Cached(ManualId(game),ArtKind.Hero);
    internal static BitmapSource? Cached(CatalogGame game)=>Artwork.Cached(Id(game),ArtKind.Hero);
    static string DescriptionPath(CatalogGame game)=>Path.Combine(Store.Root,"Explorer",Id(game)+".txt");
    internal static string? CachedDescription(CatalogGame game){try{var p=DescriptionPath(game);return File.Exists(p)&&new FileInfo(p).Length<32768?File.ReadAllText(p):null;}catch{return null;}}
    internal static void SaveDescription(CatalogGame game,string description){try{if(description.Length>8000)return;var p=DescriptionPath(game);Directory.CreateDirectory(Path.GetDirectoryName(p)!);File.WriteAllText(p,description);}catch{}}
    internal static ArtGame? Exact(IEnumerable<ArtGame> games,string name){var matches=games.Where(x=>ExplorerCore.Normal(x.Name)==ExplorerCore.Normal(name)).DistinctBy(x=>x.Id).Take(2).ToArray();return matches.Length==1?matches[0]:null;}
    internal static async Task<(string? Description,string? Header)> Steam(CatalogGame entry,Func<bool> active)
    {
        int? id=entry.SteamId;
        if(id==null){using var response=await http.GetAsync("https://store.steampowered.com/api/storesearch/?term="+Uri.EscapeDataString(entry.Name)+"&l=english&cc=ES");if(!response.IsSuccessStatusCode||!active())return (null,null);using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());if(!doc.RootElement.TryGetProperty("items",out var items)||items.ValueKind!=JsonValueKind.Array)return (null,null);var matches=items.EnumerateArray().Where(x=>x.TryGetProperty("name",out var name)&&ExplorerCore.Normal(name.GetString()??"")==ExplorerCore.Normal(entry.Name)&&x.TryGetProperty("id",out var app)&&app.TryGetInt32(out _)).Select(x=>x.GetProperty("id").GetInt32()).Distinct().Take(2).ToArray();if(matches.Length!=1)return (null,null);id=matches[0];}
        if(id<=0||!active())return (null,null);
        using var r=await http.GetAsync($"https://store.steampowered.com/api/appdetails?appids={id}&l=spanish");r.EnsureSuccessStatusCode();using var details=JsonDocument.Parse(await r.Content.ReadAsStringAsync());var appInfo=details.RootElement.GetProperty(id.ToString()!);if(!appInfo.GetProperty("success").GetBoolean())return (null,null);var data=appInfo.GetProperty("data");
        string? desc=data.TryGetProperty("short_description",out var d)?System.Net.WebUtility.HtmlDecode(Regex.Replace(d.GetString()??"","<[^>]*>","")):null;
        return (desc,data.TryGetProperty("header_image",out var h)?h.GetString():null);
    }
    internal static bool AllowedSteamImage(string? url)=>Uri.TryCreate(url,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&uri.IsDefaultPort&&uri.UserInfo.Length==0&&(uri.Host is "shared.fastly.steamstatic.com" or "shared.akamai.steamstatic.com" or "cdn.akamai.steamstatic.com" or "cdn.cloudflare.steamstatic.com" or "cdn.fastly.steamstatic.com" or "steamcdn-a.akamaihd.net" or "shared.steamstatic.com");
    internal static async Task<byte[]> SteamImage(string url)
    {
        if(!AllowedSteamImage(url))throw new IOException("Origen de imagen no admitido.");
        const int max=12*1024*1024;using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));using var r=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,timeout.Token);r.EnsureSuccessStatusCode();if(r.Content.Headers.ContentLength>max)throw new IOException("Imagen demasiado grande.");using var input=await r.Content.ReadAsStreamAsync(timeout.Token);using var output=new MemoryStream();var buffer=new byte[16384];int n;while((n=await input.ReadAsync(buffer,timeout.Token))>0){if(output.Length+n>max)throw new IOException("Imagen demasiado grande.");output.Write(buffer,0,n);}return output.ToArray();
    }
    internal static async Task<BitmapSource?> GridDb(CatalogGame entry,string key,Func<bool> active)
    {
        await gate.WaitAsync();try{
            if(!active()||string.IsNullOrWhiteSpace(key))return null;
            var match=Exact(await Artwork.Search(key,entry.Name),entry.Name);if(match==null||!active())return null;
            foreach(var kind in new[]{ArtKind.Hero,ArtKind.Landscape,ArtKind.Portrait}){
                if(!active())return null;List<ArtResult> art;try{art=await Artwork.Results(key,match.Id,kind);}catch{continue;}
                foreach(var candidate in art.Take(3)){if(!active())return null;try{var bytes=await Artwork.Download(candidate.Url);if(!active())return null;Artwork.Save(Id(entry),ArtKind.Hero,bytes);return Cached(entry);}catch{}}
            }return null;
        }finally{gate.Release();}
    }
}


