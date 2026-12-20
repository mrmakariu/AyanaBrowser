using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ayana;

internal sealed partial class Browser
{
    // One explicit request, one action. No history, page text or credentials in the
    // planning request, and no dispatch of arbitrary commands, scripts or model URLs.
    record BrowserIntent(string Action,string Value="");
    static BrowserIntent? LocalIntent(string input){
        var line=input.Trim().TrimEnd('!','?');
        var match=Regex.Match(line,@"^(?:найди|поищи|поиск|search(?: for)?)\s+(.+)$",RegexOptions.IgnoreCase);
        if(match.Success)return new("search",match.Groups[1].Value);
        match=Regex.Match(line,@"^(?:открой|перейди на|open)\s+(\S+)$",RegexOptions.IgnoreCase);
        if(match.Success&&match.Groups[1].Value.Contains('.'))return new("open",match.Groups[1].Value);
        match=Regex.Match(line,@"^(?:(?:открой|покажи|переключись на|go to)\s+)?(?:вкладк[ау]|tab)\s+(\d+)$",RegexOptions.IgnoreCase);
        if(match.Success)return new("tab",match.Groups[1].Value);
        match=Regex.Match(line,@"^(?:раздели экран с вкладкой|рядом с вкладкой|split with tab)\s+(\d+)$",RegexOptions.IgnoreCase);
        if(match.Success)return new("split",match.Groups[1].Value);
        return line.ToLowerInvariant().TrimEnd('.') switch{
            "новая вкладка" or "открой новую вкладку" or "new tab"=>new("new"),
            "следующая вкладка" or "next tab"=>new("next"),
            "предыдущая вкладка" or "previous tab"=>new("previous"),
            "закрепи вкладку" or "pin tab"=>new("pin"),
            "верни закрытую вкладку" or "reopen tab"=>new("undo"),
            "скрой строку адресов" or "hide split bar"=>new("hideSplit"),
            "покажи строку адресов" or "show split bar"=>new("showSplit"),
            "добавь в закладки" or "bookmark"=>new("bookmark"),
            "выключи звук" or "mute"=>new("mute"),
            "включи звук" or "unmute"=>new("unmute"),
            "вниз" or "прокрути вниз" or "scroll down"=>new("down"),
            "вверх" or "прокрути вверх" or "scroll up"=>new("up"),
            "убери разделение" or "unsplit"=>new("unsplit"),
            "сверни боковую панель" or "hide sidebar"=>new("hideRail"),
            "покажи боковую панель" or "show sidebar"=>new("showRail"),
            "увеличь масштаб" or "zoom in"=>new("zoomIn"),
            "уменьши масштаб" or "zoom out"=>new("zoomOut"),
            "открой ютуб" or "открой youtube"=>new("youtube"),
            "открой телеграм" or "открой telegram"=>new("telegram"),
            "открой spotify" or "открой спотифай"=>new("spotify"),
            _=>null
        };
    }
    const string ControlPrompt="""
        Classify the user's explicit browser action. Return one JSON object only,
        {"action":"name","value":"literal string"}. Allowed names:
        new, next, previous, tab (one-based number), split (one-based tab number),
        unsplit, zoomIn, zoomOut, down, up, mute, unmute, pin, bookmark,
        hideRail, showRail, hideSplit, showSplit, youtube, telegram, spotify, open (literal URL from input),
        search (verbatim search words from input). Do not guess links or rewrite text.
        For other requests use {"action":"none","value":""}.
        """;
    async Task<string> BrowserAction(string input,CancellationToken cancel){
        var page=Active;
        var nav=page.NavigationId;
        string originalChat=SelectedChat().Id;
        string fail=T("Команда не выполнена. Попробуйте «открой example.org», «вкладка 2» или «найди джаз».",
            "No action taken. Try “open example.org”, “tab 2” or “search jazz”.");
        var intent=LocalIntent(input);
        if(intent==null){
            string answer=await Completion(ControlPrompt,input,cancel,[]);
            cancel.ThrowIfCancellationRequested();
            try{
                if(answer.Length>4096)return fail;
                intent=JsonSerializer.Deserialize<BrowserIntent>(answer.Trim(),Program.Json);
            }catch(JsonException){return fail;}
        }
        cancel.ThrowIfCancellationRequested();
        if(intent==null||!IsLive||closing||page!=Active||nav!=page.NavigationId||SelectedChat().Id!=originalChat)
            return T("Контекст изменился. Команда отменена.","Context changed. Command canceled.");
        var value=intent.Value?.Trim()??"";
        var tabs=m.Tabs.Where(x=>x.Space==m.Space).OrderByDescending(x=>x.Pin).ToList();
        string result;
        switch(intent.Action){
            case "open":
                if(value.Length<4||value.Length>2048||!input.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Contains(value)
                   ||!value.Contains('.')||value.Any(char.IsControl))return fail;
                var url=value.Contains("://")?value:"https://"+value;
                if(!Addresses.Http(url)||!SecureHost(url,new Uri(url).IdnHost))return fail;
                New(url);return T("Открыла ","Opened ")+new Uri(url).IdnHost;
            case "search":
                if(value.Length==0||value.Length>512||!input.Contains(value,StringComparison.OrdinalIgnoreCase))return fail;
                New(Addresses.Search(value,m.Get("engine")));return T("Ищу в интернете · ","Searching · ")+value;
            case "new":New();return T("Открыла новую вкладку.","Opened a new tab.");
            case "youtube":New("https://www.youtube.com/");return T("Открыла YouTube.","Opened YouTube.");
            case "telegram":Panel("telegramQuick");return T("Открыла Telegram Web.","Opened Telegram Web.");
            case "spotify":Panel("spotify");return T("Открыла Spotify Web.","Opened Spotify Web.");
            case "next":case "previous":
                if(tabs.Count<2)return fail;
                SelectPage(tabs[(tabs.IndexOf(page)+(intent.Action=="next"?1:tabs.Count-1))%tabs.Count]);
                return T("Переключила вкладку.","Switched tabs.");
            case "tab":case "split":
                if(!int.TryParse(value,out int n)||n<1||n>tabs.Count)return fail;
                var other=tabs[n-1];
                if(intent.Action=="tab"){SelectPage(other);return T("Открыла вкладку ","Opened tab ")+n;}
                if(page==other||page.Url==""||other.Url=="")return fail;
                await Command("split",other.Id);return T("Разделила экран.","Split the screen.");
            case "unsplit":await Command("split",page.Id);return T("Выключила разделение.","Closed split view.");
            case "hideRail":case "showRail":
                bool visible=intent.Action=="showRail";
                if(m.On("rail",true)!=visible)await Command("toggleRail","");
                return visible?T("Показала панель.","Showed sidebar."):T("Свернула панель.","Hid sidebar.");
            case "undo":
                if(m.Closed.Count==0)return fail;
                await Command("undo","");return T("Вернула вкладку.","Reopened tab.");
            case "hideSplit":case "showSplit":
                if(Other==null)return fail;
                bool strip=intent.Action=="showSplit";
                if(m.On("splitBar",true)!=strip)await Command("splitBar","");
                return strip?T("Показала строку адресов.","Showed split bar."):T("Скрыла строку адресов.","Hid split bar.");
            case "pin":
                if(!page.Pin)await Command("pin",page.Id);
                return T("Закрепила вкладку.","Pinned tab.");
            case "bookmark":
                if(!Addresses.Http(page.Url))return fail;
                if(!m.Marks.Any(x=>x.Url==page.Url))await Command("mark","");
                return T("Страница в закладках.","Page bookmarked.");
            case "mute":case "unmute":
                if(page.Muted!=(intent.Action=="mute"))await Command("mute",page.Id);
                return page.Muted?T("Звук выключен.","Muted."):T("Звук включён.","Unmuted.");
            case "zoomIn":case "zoomOut":
                if(page.Core==null)return fail;
                await Command("zoom",intent.Action=="zoomIn"?"+":"-");
                return T("Масштаб · ","Zoom · ")+Math.Round(page.View!.ZoomFactor*100)+"%";
            case "down":case "up":
                if(page.Core==null)return fail;
                bool down=intent.Action=="down";
                await page.Core.ExecuteScriptAsync(down?"window.scrollBy(0,innerHeight*.8)":"window.scrollBy(0,-innerHeight*.8)");
                result=down?T("Прокрутила вниз.","Scrolled down."):T("Прокрутила вверх.","Scrolled up.");
                break;
            default:return fail;
        }
        return result;
    }
}
