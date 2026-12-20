using System.Web;
namespace Ayana;

internal sealed partial class Browser
{
    static bool Google(Uri uri)=>uri.Scheme=="https"&&uri.Host is "www.google.com" or "google.com" or "www.google.ru" or "google.ru" or "sorry.google.com";
    internal static bool GoogleChallenge(string address,int status)=>Uri.TryCreate(address,UriKind.Absolute,out var uri)
        &&Google(uri)&&(uri.AbsolutePath.StartsWith("/sorry/")||uri.Host=="sorry.google.com"||
                       uri.AbsolutePath=="/search"&&status is 403 or 429);
    internal static string GoogleQuery(string address){
        if(!Uri.TryCreate(address,UriKind.Absolute,out var uri)||!Google(uri))return "";
        var args=HttpUtility.ParseQueryString(uri.Query);
        if(uri.AbsolutePath!="/search"){
            if(!Uri.TryCreate(args["continue"],UriKind.Absolute,out uri)||!Google(uri)||uri.AbsolutePath!="/search")return "";
            args=HttpUtility.ParseQueryString(uri.Query);
        }
        return Short(args["q"],2048);
    }
}
