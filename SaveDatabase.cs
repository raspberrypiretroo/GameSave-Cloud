using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace GameSaveCloud;

internal record SaveCandidate(string Path,string Detail){public override string ToString()=>Path+"  ·  "+Detail;}
internal static class SaveDatabase
{
    const string Meta="https://api.github.com/repos/mtkennerly/ludusavi-manifest/contents/data/manifest.yaml?ref=master", Raw="https://raw.githubusercontent.com/mtkennerly/ludusavi-manifest/master/data/manifest.yaml";
    const int Limit=50_000_000;internal static string FilePath=>Path.Combine(Store.Root,"Ludusavi","manifest.yaml");internal static bool Installed=>File.Exists(FilePath);
    static readonly HttpClient client=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(60)};
    static SaveDatabase(){client.DefaultRequestHeaders.UserAgent.ParseAdd("GameSaveCloud/0.8");}
    static async Task<byte[]> Fetch(string url,int max){using var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead);response.EnsureSuccessStatusCode();if(response.Content.Headers.ContentLength>max)throw new IOException("Base de datos demasiado grande.");using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(60));using var input=await response.Content.ReadAsStreamAsync(cancel.Token);using var output=new MemoryStream();var buf=new byte[32768];int count;while((count=await input.ReadAsync(buf,cancel.Token))>0){if(output.Length+count>max)throw new IOException("Base de datos demasiado grande.");output.Write(buf,0,count);}return output.ToArray();}
    static async Task<string> RemoteHash(){using var json=JsonDocument.Parse(await Fetch(Meta,1_000_000));string sha=json.RootElement.GetProperty("sha").GetString()??"";if(!Regex.IsMatch(sha,"^[a-f0-9]{40}$"))throw new IOException("Huella de base de datos no válida.");return sha;}
    internal static string Hash(byte[] bytes){using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA1);hash.AppendData(Encoding.UTF8.GetBytes("blob "+bytes.Length+"\0"));hash.AppendData(bytes);return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();}
    internal static async Task<string> Status(){var remote=await RemoteHash();if(!Installed)return "Ludusavi · Sin descargar";return Hash(await File.ReadAllBytesAsync(FilePath))==remote?"Ludusavi · Actualizada ("+DateTime.Now.ToString("dd/MM HH:mm")+")":"Ludusavi · Actualización disponible";}
    internal static async Task Update(){var remote=await RemoteHash();var bytes=await Fetch(Raw,Limit);if(Hash(bytes)!=remote)throw new IOException("La base cambió durante la descarga. Vuelve a intentarlo.");var parsed=await Task.Run(()=>Parse(Encoding.UTF8.GetString(bytes)));if(parsed.Count<100)throw new IOException("Formato de base de datos no reconocido.");LocalFiles.Write(FilePath,bytes);}
    // Restricted read-only parser for the manifest's game -> files -> path mapping.
    // No YAML tags, aliases, values or executable content are interpreted.
    internal static Dictionary<string,List<string>> Parse(string yaml){var result=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);List<string>? current=null;bool files=false;using var reader=new StringReader(yaml);string? line;while((line=reader.ReadLine())!=null){if(line.Length>4096||string.IsNullOrWhiteSpace(line)||line.TrimStart().StartsWith('#'))continue;int indent=line.Length-line.TrimStart(' ').Length;var trimmed=line.Trim();if(indent==0){files=false;current=null;var key=Key(trimmed);if(key!=null&&trimmed.EndsWith(':')){if(!result.TryGetValue(key,out current))result[key]=current=new();}}else if(indent==2){files=trimmed=="files:";}else if(indent==4&&files&&current!=null){var key=Key(trimmed);if(key!=null&&key.Length<900)current.Add(key);}}return result;}
    static string? Key(string s){int colon=s.LastIndexOf(':');if(colon<1)return null;string key=s[..colon].Trim();if(key[0]=='\''&&key.EndsWith('\''))return key[1..^1].Replace("''","'");if(key[0]=='"'&&key.EndsWith('"')){try{return JsonSerializer.Deserialize<string>(key);}catch{return null;}}if(key[0] is '!' or '&' or '*' or '[' or '{')return null;return key;}

}

