using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;
namespace GameSaveCloud;

internal sealed class GameEntry
{
    public string Name {get;set;}="";
    public string Id {get;set;}="";
    public string Exe {get;set;}="";
    public string Args {get;set;}="";
    public bool IsLauncher {get;set;}
    public string Folder {get;set;}="";
    public int? SteamId {get;set;}
    public string Baseline {get;set;}="";
    public string Account {get;set;}="";
}
internal sealed class Settings
{
    public string DeviceId {get;set;}=Guid.NewGuid().ToString("N");
    public string Device {get;set;}=Environment.MachineName;
    public string AppKey {get;set;}="";
    public string ProtectedToken {get;set;}="";
    public string Account {get;set;}="";
    public string AccountName {get;set;}="";
    public string ArtworkKey {get;set;}="";
    public bool Dark {get;set;}=true;
    public bool FullScreen {get;set;}
    public List<GameEntry> Games {get;set;}=new();
}
internal static class Store
{
    internal static string Root => Environment.GetEnvironmentVariable("GAMESAVECLOUD_TEST_ROOT") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GameSaveCloud");
    internal static Settings Load()=>File.Exists(Path.Combine(Root,"settings.json"))?JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(Root,"settings.json")))??throw new IOException("Configuración inválida"):new();
    internal static void Save(Settings s)=>LocalFiles.Write(Path.Combine(Root,"settings.json"),JsonSerializer.SerializeToUtf8Bytes(s,new JsonSerializerOptions{WriteIndented=true}));
    internal static string GameId(string s)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s.Trim().Normalize().ToUpperInvariant()))).ToLowerInvariant();
}
internal static class Covers {internal static bool ValidId(string s)=>s.Length is >0 and <200&&s.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-'||c=='_');}
internal static class LocalFiles
{
    internal static void Write(string path,byte[] data){Directory.CreateDirectory(Path.GetDirectoryName(path)!);string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{using(var f=new FileStream(tmp,FileMode.CreateNew)){f.Write(data);f.Flush(true);}File.Move(tmp,path,true);}finally{if(File.Exists(tmp))File.Delete(tmp);}}
}
internal static class Secrets
{
    [StructLayout(LayoutKind.Sequential)] struct Blob { public int Len; public IntPtr Data; }
    [DllImport("crypt32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool CryptProtectData(ref Blob input,string? desc,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("crypt32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool CryptUnprotectData(ref Blob input,IntPtr desc,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    static byte[] Transform(byte[] data,bool protect){var input=new Blob{Len=data.Length,Data=Marshal.AllocHGlobal(data.Length)};Marshal.Copy(data,0,input.Data,data.Length);try{Blob output;bool ok=protect?CryptProtectData(ref input,null,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output):CryptUnprotectData(ref input,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output);if(!ok)throw new IOException("No se pudo acceder al almacén de credenciales de Windows.");try{var b=new byte[output.Len];Marshal.Copy(output.Data,b,0,b.Length);return b;}finally{LocalFree(output.Data);}}finally{Marshal.FreeHGlobal(input.Data);}}
    internal static string Protect(string s)=>Convert.ToBase64String(Transform(Encoding.UTF8.GetBytes(s),true));
    internal static string Unprotect(string s)=>string.IsNullOrEmpty(s)?"":Encoding.UTF8.GetString(Transform(Convert.FromBase64String(s),false));
}
