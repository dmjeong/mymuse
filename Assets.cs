global using System.IO;
global using System.Net.Http;
global using System.Text.Json;
global using System.Text;
global using System.Diagnostics;
global using System.Security.Cryptography;
using System.IO.Compression;
namespace MyMuse;

public record Options(string Folder,int Context=16384,bool Vision=false,bool Auto=false,bool Cpu=false);
public record Turn(string role,string content);
public static class Assets
{
    const string Repo="https://huggingface.co/meta-models/Muse-Glimmer-1.5-30B-GGUF/resolve/916bf4e6737f6e99751310a7d4c569f21da516aa/";
    const string Release="https://github.com/ggml-org/llama.cpp/releases/download/b13563/";
    public const string Model="Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf", Vision="mmproj-Muse-Glimmer-1.5-30B-INT4.gguf";
    public static readonly Dictionary<string,string> Hashes=new(){
        [Model]="ded20b3bb3e98b9872a53e6e4c59b4b2e4c77d793c9559ac5c534d415addeb91",
        [Vision]="7b7ccaf0d05732d42c6c41add16616086cffdf426c7c55b9460db82429da2827",
        ["llama-b13563-bin-win-cuda-12.4-x64.zip"]="dced4fab3ebf0da06bf015412d7ea37efcfb0df32b9a00b2b3dc352cca8ae90d",
        ["cudart-llama-bin-win-cuda-12.4-x64.zip"]="8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6"};
    public static async Task Verify(string path,string hash,CancellationToken ct){
        using var f=File.OpenRead(path);
        if(!Convert.ToHexString(await SHA256.HashDataAsync(f,ct)).Equals(hash,StringComparison.OrdinalIgnoreCase))
            throw new IOException("검증 실패 • "+Path.GetFileName(path)+" 파일을 다시 준비하세요.");
    }
    public static async Task Prepare(Options o,bool download,IProgress<string> status,CancellationToken ct){
        Directory.CreateDirectory(o.Folder);
        using var http=new HttpClient{Timeout=Timeout.InfiniteTimeSpan};
        foreach(var (file,hash) in Hashes){
            if(file==Vision&&!o.Vision)continue;
            var path=Path.Combine(o.Folder,file);
            if(!File.Exists(path)){
                if(!download)throw new IOException("준비 필요 • "+file);
                var temp=path+".part";
                using(var response=await http.GetAsync((file.EndsWith(".zip")?Release:Repo)+file,HttpCompletionOption.ResponseHeadersRead,ct)){
                    response.EnsureSuccessStatusCode();
                    await using var input=await response.Content.ReadAsStreamAsync(ct);
                    await using var output=File.Create(temp);
                    var buffer=new byte[1024*256];
                    var sw=Stopwatch.StartNew();
                    int n;
                    while((n=await input.ReadAsync(buffer,ct))>0){
                        await output.WriteAsync(buffer.AsMemory(0,n),ct);
                        if(sw.ElapsedMilliseconds>300){status.Report($"받는 중   {file}   {output.Length/1048576:N0} MB");sw.Restart();}
                    }
                }
                status.Report("검증 중   "+file);
                await Verify(temp,hash,ct);
                File.Move(temp,path);
            }else{
                status.Report("검증 중   "+file);
                await Verify(path,hash,ct);
            }
        }
    }
    public static string Extract(string folder,string dest){
        foreach(var file in Hashes.Keys.Where(f=>f.EndsWith(".zip")))
        {
            using var zip=ZipFile.OpenRead(Path.Combine(folder,file));
            foreach(var e in zip.Entries.Where(e=>e.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||e.Name=="llama-server.exe"))
                e.ExtractToFile(Path.Combine(dest,e.Name),true);
        }
        return Path.Combine(dest,"llama-server.exe");
    }
}
