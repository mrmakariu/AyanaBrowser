using System.Net.Http;
using System.Text.Json;
namespace Ayana;

internal static class Suggestions
{
    static readonly HttpClient http=new(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){
        MaxResponseContentBufferSize=65536,Timeout=TimeSpan.FromSeconds(4)
    };
    internal static string Provider(string engine){
        if(string.IsNullOrWhiteSpace(engine))return "Google";
        if(!Uri.TryCreate(engine,UriKind.Absolute,out var uri)||!uri.IsDefaultPort||uri.Scheme!="https"||
            uri.UserInfo.Length!=0||!engine.Contains("{q}"))return "";
        return (uri.Host,uri.AbsolutePath.TrimEnd('/')) switch{
            ("google.com" or "www.google.com" or "www.google.ru" or "google.ru","/search")=>"Google",
            ("ya.ru" or "yandex.ru" or "yandex.com" or "www.yandex.ru","/search")=>"Яндекс",
            ("duckduckgo.com" or "www.duckduckgo.com","")=>"DuckDuckGo",
            ("bing.com" or "www.bing.com","/search")=>"Bing",
            ("search.brave.com","/search")=>"Brave",
            _=>""
        };
    }
    public static string? Endpoint(string input,string engine,bool en){
        string query=input.TrimStart();
        if(query.Length is <1 or >96||!query.Any(char.IsLetter)||
           query.Any(c=>!char.IsLetterOrDigit(c)&&!" -'".Contains(c))||
           query.TrimEnd().Equals("localhost",StringComparison.OrdinalIgnoreCase)||query.Split(' ').Any(s=>s.Length>30||s.Count(char.IsDigit)>6))return null;
        var lang=en?"en":"ru";
        var prefix=Provider(engine) switch{
            "Google"=>"https://suggestqueries.google.com/complete/search?client=firefox&hl="+lang+"&q=",
            "Яндекс"=>"https://suggest.yandex.ru/suggest-ya.cgi?v=4&json=1&uil="+lang+"&part=",
            "DuckDuckGo"=>"https://duckduckgo.com/ac/?type=list&q=",
            "Bing"=>"https://api.bing.com/osjson.aspx?query=",
            "Brave"=>"https://search.brave.com/api/suggest?q=",
            _=>null};
        return prefix==null?null:prefix+Uri.EscapeDataString(query);
    }
    internal static string[] Parse(string json){
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Array||root.GetArrayLength()<2||root[1].ValueKind!=JsonValueKind.Array)return [];
        return root[1].EnumerateArray().Where(o=>o.ValueKind==JsonValueKind.String)
            .Select(o=>o.GetString()!.Trim()).Where(x=>x.Length is >0 and <=140&&!x.Any(char.IsControl))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToArray();
    }
    internal static async Task<string[]> Query(string text,string engine,bool en,CancellationToken cancel){
        var uri=Endpoint(text,engine,en);
        if(uri==null)return [];
        return Parse(await http.GetStringAsync(uri,cancel));
    }
}

internal sealed partial class Browser
{
    CancellationTokenSource? suggestStop;
    async Task Suggest(string text,string revision){
        suggestStop?.Cancel();
        if(guest||!m.On("suggest",true)||!m.On("onlineSuggest",true)||Program.Test&&Environment.GetEnvironmentVariable("AYANA_TEST_SUGGESTIONS")!="1")return;
        using var source=new CancellationTokenSource();
        suggestStop=source;
        var engine=m.Get("engine");
        try{
            var results=await Suggestions.Query(text,engine,En,source.Token);
            if(!source.IsCancellationRequested&&IsLive&&!closing&&engine==m.Get("engine")&&m.On("onlineSuggest",true)&&m.On("suggest",true))
                Send(new{kind="suggestions",revision,text,provider=Suggestions.Provider(engine),items=results});
        }catch(Exception e) when(e is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException){}
        finally{if(suggestStop==source)suggestStop=null;}
    }
}
