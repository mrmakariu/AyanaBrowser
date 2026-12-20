using System.Net.Http;
using System.Text.Json;
namespace Ayana;

internal static class Suggestions
{
    static readonly HttpClient http=new(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){
        MaxResponseContentBufferSize=65536,Timeout=TimeSpan.FromSeconds(4)
    };
    public static string? Endpoint(string input,string engine,bool en){
        string query=input.Trim();
        if(query.Length is <2 or >96||!query.Any(char.IsLetter)||
           query.Any(c=>!char.IsLetterOrDigit(c)&&!" -'".Contains(c))||
           query.Equals("localhost",StringComparison.OrdinalIgnoreCase)||query.Split(' ').Any(s=>s.Length>30||s.Count(char.IsDigit)>6))return null;
        var lang=en?"en":"ru";
        var prefix=engine switch{
            "" or "https://www.google.com/search?q={q}"=>"https://suggestqueries.google.com/complete/search?client=firefox&hl="+lang+"&q=",
            "https://ya.ru/search/?text={q}"=>"https://suggest.yandex.ru/suggest-ya.cgi?v=4&json=1&uil="+lang+"&part=",
            "https://duckduckgo.com/?q={q}"=>"https://duckduckgo.com/ac/?type=list&q=",
            "https://www.bing.com/search?q={q}"=>"https://api.bing.com/osjson.aspx?query=",
            "https://search.brave.com/search?q={q}"=>"https://search.brave.com/api/suggest?q=",
            _=>null};
        return prefix==null?null:prefix+Uri.EscapeDataString(query);
    }
    internal static string[] Parse(string json){
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Array||root.GetArrayLength()<2||root[1].ValueKind!=JsonValueKind.Array)return [];
        return root[1].EnumerateArray().Where(o=>o.ValueKind==JsonValueKind.String)
            .Select(o=>o.GetString()!.Trim()).Where(x=>x.Length is >0 and <=140&&!x.Any(char.IsControl))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToArray();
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
        if(guest||!m.On("suggest",true)||!m.On("onlineSuggest",true)||Program.Test)return;
        using var source=new CancellationTokenSource();
        suggestStop=source;
        var engine=m.Get("engine");
        try{
            var results=await Suggestions.Query(text,engine,En,source.Token);
            if(!source.IsCancellationRequested&&IsLive&&!closing&&engine==m.Get("engine")&&m.On("onlineSuggest",true)&&m.On("suggest",true))
                Send(new{kind="suggestions",revision,text,items=results});
        }catch(Exception e) when(e is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException){}
        finally{if(suggestStop==source)suggestStop=null;}
    }
}
