using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace GameSaveCloud;

internal enum ArtKind { Portrait, Landscape, Hero, Logo, Icon }
internal record ArtGame(int Id,string Name) { public override string ToString()=>Name; }
internal record ArtResult(string Url,string Thumb,int Width,int Height);

internal static class Artwork
{
    const int Max=12*1024*1024;
    static readonly HttpClient http=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(20)};
    internal static string Label(ArtKind kind)=>kind switch {ArtKind.Portrait=>"Carátula vertical",ArtKind.Landscape=>"Carátula horizontal",ArtKind.Hero=>"Fondo",ArtKind.Logo=>"Logotipo",_=>"Icono"};
    internal static string Stem(ArtKind kind)=>kind switch {ArtKind.Portrait=>"p",ArtKind.Landscape=>"",ArtKind.Hero=>"_hero",ArtKind.Logo=>"_logo",_=>"_icon"};
    internal static string PathFor(string id,ArtKind kind)
    {
        if(!Covers.ValidId(id))throw new IOException("Identificador de juego no válido.");
        return kind==ArtKind.Portrait?Path.Combine(Store.Root,"Covers",id+".jpg"):Path.Combine(Store.Root,"Artwork",id,kind+".png");
    }
    internal static BitmapSource Decode(byte[] bytes,int width=1920)
    {
        if(bytes.Length==0||bytes.Length>Max)throw new IOException("Imagen vacía o mayor de 12 MB.");
        using var s=new MemoryStream(bytes);
        var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.DecodePixelWidth=width;image.StreamSource=s;image.EndInit();image.Freeze();
        if(image.PixelHeight>8000||image.PixelWidth>8000)throw new IOException("Imagen demasiado grande.");
        return image;
    }
    internal static BitmapSource? Cached(string id,ArtKind kind)
    {try{var p=PathFor(id,kind);return File.Exists(p)?Decode(File.ReadAllBytes(p)):null;}catch{return null;}}
    internal static void Save(string id,ArtKind kind,byte[] bytes)
    {
        var image=Decode(bytes,kind==ArtKind.Portrait?600:1920);
        string path=PathFor(id,kind);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{using(var f=File.Create(temp)){BitmapEncoder encoder=kind==ArtKind.Portrait?new JpegBitmapEncoder{QualityLevel=93}:new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));encoder.Save(f);}if(new FileInfo(temp).Length>Max)throw new IOException("Imagen demasiado grande.");File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static void Import(string id,ArtKind kind,string path)
    {if(new FileInfo(path).Length>Max)throw new IOException("La imagen pesa más de 12 MB.");Save(id,kind,File.ReadAllBytes(path));}
    static async Task<JsonDocument> Api(string key,string endpoint)
    {
        if(string.IsNullOrWhiteSpace(key))throw new IOException("Introduce tu clave de SteamGridDB.");
        using var req=new HttpRequestMessage(HttpMethod.Get,"https://www.steamgriddb.com/api/v2/"+endpoint);
        req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key.Trim());req.Headers.UserAgent.ParseAdd("GameSaveCloud/0.8");
        using var r=await http.SendAsync(req);
        if(r.StatusCode==System.Net.HttpStatusCode.Unauthorized||r.StatusCode==System.Net.HttpStatusCode.Forbidden)throw new IOException("Clave de SteamGridDB no válida.");
        r.EnsureSuccessStatusCode();return JsonDocument.Parse(await r.Content.ReadAsStringAsync());
    }
    internal static async Task<List<ArtGame>> Search(string key,string query)
    {using var doc=await Api(key,"search/autocomplete/"+Uri.EscapeDataString(query));return doc.RootElement.GetProperty("data").EnumerateArray().Take(50).Select(x=>new ArtGame(x.GetProperty("id").GetInt32(),x.GetProperty("name").GetString()??"Juego")).ToList();}
    internal static async Task<List<ArtResult>> Results(string key,int id,ArtKind kind)
    {
        string endpoint=kind switch{ArtKind.Hero=>"heroes",ArtKind.Logo=>"logos",ArtKind.Icon=>"icons",_=>"grids"};
        using var doc=await Api(key,endpoint+"/game/"+id+"?types=static&nsfw=false&humor=false&mimes=image%2Fpng%2Cimage%2Fjpeg");
        return doc.RootElement.GetProperty("data").EnumerateArray().Where(x=>!x.TryGetProperty("nsfw",out var ns)||ns.ValueKind!=JsonValueKind.True)
            .Select(x=>new ArtResult(x.GetProperty("url").GetString()??"",x.GetProperty("thumb").GetString()??"",x.GetProperty("width").GetInt32(),x.GetProperty("height").GetInt32()))
            .Where(x=>kind==ArtKind.Portrait?x.Height>x.Width:kind==ArtKind.Landscape?x.Width>x.Height:true).Take(24).ToList();
    }
    internal static async Task<byte[]> Download(string url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!(uri.Host.Equals("cdn.steamgriddb.com",StringComparison.OrdinalIgnoreCase)||uri.Host.Equals("cdn2.steamgriddb.com",StringComparison.OrdinalIgnoreCase))||!uri.IsDefaultPort||uri.UserInfo.Length!=0)throw new IOException("Dirección de imagen no admitida.");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var r=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,timeout.Token);r.EnsureSuccessStatusCode();
        if(r.Content.Headers.ContentLength>Max)throw new IOException("Imagen demasiado grande.");
        using var input=await r.Content.ReadAsStreamAsync(timeout.Token);using var output=new MemoryStream();var buffer=new byte[16384];int n;
        while((n=await input.ReadAsync(buffer,timeout.Token))>0){if(output.Length+n>Max)throw new IOException("Imagen demasiado grande.");output.Write(buffer,0,n);}return output.ToArray();
    }
}

