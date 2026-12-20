using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
namespace Ayana;

internal sealed partial class Browser
{
    // Match host labels, not arbitrary substrings or a URL in a query parameter.
    static readonly HashSet<string> AdHosts=new("""
        doubleclick.net googleadservices.com googlesyndication.com google-analytics.com googletagmanager.com
        adservice.google.com ads.yahoo.com adnxs.com adsrvr.org adform.net criteo.com criteo.net
        taboola.com outbrain.com scorecardresearch.com hotjar.com clarity.ms mc.yandex.ru mc.yandex.com
        an.yandex.ru an.yandex.com adfox.ru adfox.yandex.ru adfox.yandex.com yandexadexchange.net
        top-fwz1.mail.ru ad.mail.ru ads.vk.com ads.vk.ru adsrvr.ru rtb.sape.ru adriver.ru adspirit.de
        pixel.facebook.com connect.facebook.net amazon-adsystem.com moatads.com ads-twitter.com
        ads.linkedin.com ads.pinterest.com analytics.tiktok.com ads.tiktok.com ads.snapchat.com
        ads.reddit.com ads.youtube.com ads-api.twitter.com ads.microsoft.com bat.bing.com
        ad.doubleclick.net advertising.com adsafeprotected.com adroll.com adrollmap.com adsystem.com
        adtech.de adtechus.com adtelligent.com advertising.yahoo.com adzerk.net adzerk.com
        pubmatic.com openx.net openx.com rubiconproject.com casalemedia.com smartadserver.com
        sharethrough.com seedtag.com teads.tv bidswitch.net contextweb.com bidr.io bidvertiser.com
        indexexchange.com lijit.com sovrn.com 3lift.com triplelift.com yieldmo.com media.net
        ad-delivery.net adition.com adsymptotic.com admixer.net adcolony.com adhese.com
        admanmedia.com adpushup.com adscale.de revcontent.com mathtag.com demdex.net
        bluekai.com quantserve.com quantcount.com everesttech.net serving-sys.com securepubads.g.doubleclick.net
        exoclick.com exosrv.com popads.net popcash.net propellerads.com mgid.com nativeads.com
        buysellads.com carbonads.net adsterra.com hilltopads.net richads.com rtbhouse.com
        trafmag.com traforet.com advertur.ru mixadvert.com teaserfast.ru directadvert.ru marketgid.com
        tns-counter.ru counter.yadro.ru top100.rambler.ru tns-counter.com weborama.fr
        analytics.twitter.com analytics.yahoo.com snap.licdn.com pixel.wp.com pixel.advertising.com
        pagead2.googlesyndication.com adservice.google.ru adservice.google.co.uk
        """.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries),StringComparer.OrdinalIgnoreCase);
    static readonly string[] AdPaths=["/pagead/ads","/pagead/js/adsbygoogle.js","/adsbygoogle.js","/ads/banner/",
        "/ads/serve/","/adserver/serve/","/adserver/ad/","/advertisement/banner/","/ads/delivery/","/advertising/banner/"];
    internal static bool Block(string host){
        host=host.TrimEnd('.');
        while(true){
            if(AdHosts.Contains(host))return true;
            int dot=host.IndexOf('.');
            if(dot<0)return false;
            host=host[(dot+1)..];
        }
    }
    static string ShieldHost(string address)=>Uri.TryCreate(address,UriKind.Absolute,out var uri)&&uri.Scheme is "http" or "https"?uri.IdnHost.ToLowerInvariant():"";
    bool ProtectedSite(string address)=>m.On("shield",true)&&!m.On("allowAds."+ShieldHost(address));
    static bool IsAd(Uri uri)=>uri.Scheme is "https" or "http"&&(Block(uri.IdnHost)||
        AdPaths.Any(part=>part.EndsWith('/')?uri.AbsolutePath.Contains(part,StringComparison.OrdinalIgnoreCase):
            uri.AbsolutePath.EndsWith(part,StringComparison.OrdinalIgnoreCase)));
    const string Cosmetics="""
      (active=>{
        const key=Symbol.for('ayana.ad.css.v1')
        if(!active){
          if(window[key])document.adoptedStyleSheets=document.adoptedStyleSheets.filter(s=>s!==window[key])
          return
        }
        if(!window[key]){
          const css=new CSSStyleSheet()
          css.replaceSync('ins.adsbygoogle,[data-ad-slot],[data-ad-client^="ca-pub-"],[id^="div-gpt-ad-"],[id^="google_ads_iframe_"],.ad-slot,.ad-unit,.ad-banner,.ad-container,.ads-container,.advertisement,.sponsored-ad,.banner-ad,.ad-wrapper,.advertising-banner,[class~="ad-placeholder"],[data-adfox-id],iframe[src*="//ads."],iframe[src*=".doubleclick.net/"],iframe[src*=".googlesyndication.com/"],ytd-promoted-sparkles-web-renderer,ytd-in-feed-ad-layout-renderer,ytd-promoted-video-renderer,ytd-display-ad-renderer,ytd-ad-slot-renderer,ytd-companion-slot-renderer{display:none!important}')
          window[key]=css
        }
        if(!document.adoptedStyleSheets.includes(window[key]))document.adoptedStyleSheets=[...document.adoptedStyleSheets,window[key]]
      })
      """;
    async Task ApplyCosmetics(Page page){
        if(page.Core is not {} core||ShieldHost(page.Url)=="")return;
        try{
            await core.ExecuteScriptAsync(Cosmetics+(ProtectedSite(page.Url)&&m.On("hideAds",true)?"(true)":"(false)"));
        }catch(Exception e) when(e is COMException or InvalidOperationException){}
    }
    void UpdateShield(){
        foreach(var page in m.Tabs.Where(t=>t.Core!=null))_=ApplyCosmetics(page);
    }
    bool countPending;
    async Task FlushShield(){
        if(countPending)return;
        countPending=true;
        await Task.Delay(350);
        countPending=false;
        if(IsLive&&!closing)Send(new{kind="adCount",page=Active.Id,count=Active.Blocked,total=m.Blocked});
    }
    void SetupProtection(Page page,CoreWebView2 core){
        foreach(var domain in AdHosts)
            core.AddWebResourceRequestedFilter("*://*"+domain.ToLowerInvariant()+"/*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        foreach(var path in AdPaths)
            core.AddWebResourceRequestedFilter("*://*"+path+"*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested+=(sender,e)=>{
            if(page.Core!=core||!ProtectedSite(page.Url))return;
            if(e.ResourceContext==CoreWebView2WebResourceContext.Document){
                var headers=e.Request.Headers;
                if(!headers.Contains("Sec-Fetch-Dest")||headers.GetHeader("Sec-Fetch-Dest") is not ("iframe" or "frame"))return;
            }
            if(!Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var uri)||!IsAd(uri))return;
            e.Response=core.Environment.CreateWebResourceResponse(null,204,"No Content","Cache-Control: no-store\r\nContent-Length: 0");
            m.Blocked++;page.Blocked++;Dirty();_=FlushShield();
        };
        core.DOMContentLoaded+=(sender,e)=>{if(page.Core==core&&e.NavigationId==page.NavigationId)_=ApplyCosmetics(page);};
        core.PermissionRequested+=(_,e)=>RequestPermission(core,e);
    }
}
