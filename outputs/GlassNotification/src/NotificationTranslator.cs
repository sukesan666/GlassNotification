using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Glass {
public sealed class NotificationTranslation {
 public string Target {get;set;}
 // Null when that field was empty, already in the target language, or could not be translated.
 public string Title {get;set;}public string Body {get;set;}
 public bool HasText {get{return Title!=null||Body!=null;}}
}
public interface INotificationTranslator {
 // Always calls completed exactly once, on the caller's synchronization context, even on failure.
 // The translator never modifies the notification: the caller decides whether the result still applies.
 void Translate(SystemNotification notification,string targetLanguage,Action<SystemNotification,NotificationTranslation> completed);
}
public sealed class TranslationLanguageChoice {
 public string Code {get;private set;}public string Label {get;private set;}
 public TranslationLanguageChoice(string code,string label){Code=code;Label=label;}
 public override string ToString(){return Label;}
}
public static class TranslationLanguages {
 public const string Default="ja";
 public static readonly TranslationLanguageChoice[] Choices={
  new TranslationLanguageChoice("ja","日本語"),new TranslationLanguageChoice("en","English"),
  new TranslationLanguageChoice("zh-CN","中文（简体）"),new TranslationLanguageChoice("zh-TW","中文（繁體）"),
  new TranslationLanguageChoice("ko","한국어"),new TranslationLanguageChoice("es","Español"),
  new TranslationLanguageChoice("fr","Français"),new TranslationLanguageChoice("de","Deutsch"),
  new TranslationLanguageChoice("pt","Português"),new TranslationLanguageChoice("ru","Русский"),
 };
 public static string Normalize(string code){
  foreach(var choice in Choices)if(string.Equals(choice.Code,code,StringComparison.OrdinalIgnoreCase))return choice.Code;
  return Default;
 }
 public static int IndexOf(string code){
  string normalized=Normalize(code);
  for(int i=0;i<Choices.Length;i++)if(Choices[i].Code==normalized)return i;
  return 0;
 }
 // "zh-CN" and "zh-TW" are different targets; otherwise compare the primary subtag ("en-US" ~ "en").
 internal static bool SameLanguage(string detected,string target){
  if(string.IsNullOrEmpty(detected)||string.IsNullOrEmpty(target))return false;
  if(string.Equals(detected,target,StringComparison.OrdinalIgnoreCase))return true;
  if(target.StartsWith("zh",StringComparison.OrdinalIgnoreCase))return false;
  return string.Equals(Primary(detected),Primary(target),StringComparison.OrdinalIgnoreCase);
 }
 static string Primary(string code){int dash=code.IndexOf('-');return dash<0?code:code.Substring(0,dash);}
}
// Sends notification text to the public Google Translate endpoint. Off by default; the settings UI states that text leaves the PC.
public sealed class GoogleNotificationTranslator : INotificationTranslator {
 const string Endpoint="https://translate.googleapis.com/translate_a/single?client=gtx&dt=t&sl=auto&tl=";
 const int CacheCapacity=256;const int TimeoutMilliseconds=6000;
 readonly object gate=new object();
 readonly Dictionary<string,string> cache=new Dictionary<string,string>(StringComparer.Ordinal);
 readonly Queue<string> cacheOrder=new Queue<string>();
 readonly Func<string,string,string> requester;
 // Raised on the caller's synchronization context when a request fails (network, blocked endpoint, unexpected response).
 public event Action<string> Failed;
 public GoogleNotificationTranslator():this(null){}
 internal GoogleNotificationTranslator(Func<string,string,string> request){requester=request??Request;}
 public void Translate(SystemNotification notification,string targetLanguage,Action<SystemNotification,NotificationTranslation> completed){
  if(notification==null||completed==null)return;
  string target=TranslationLanguages.Normalize(targetLanguage);
  string title=notification.Title,body=notification.Body;
  var context=SynchronizationContext.Current;
  Task.Factory.StartNew(delegate{
   var result=new NotificationTranslation {Target=target};string error=null;
   try{
    result.Title=TranslateText(title,target,ref error);
    result.Body=TranslateText(body,target,ref error);
   }catch(Exception e){
    // Never let an unexpected failure vanish inside the task without completing the request.
    result.Title=result.Body=null;error=e.Message;
    DiagnosticLog.Write("translation failed unexpectedly: "+e);
   }
   var failed=error==null?null:Failed;
   Action finish=delegate{
    if(failed!=null)failed(error);
    completed(notification,result);
   };
   if(context!=null)context.Post(delegate{finish();},null);else finish();
  },CancellationToken.None,TaskCreationOptions.None,TaskScheduler.Default);
 }
 // Returns null when the text is empty, already in the target language, or the request fails.
 internal string TranslateText(string text,string target){string error=null;return TranslateText(text,target,ref error);}
 string TranslateText(string text,string target,ref string error){
  if(string.IsNullOrWhiteSpace(text))return null;
  string key=target+"\n"+text;
  lock(gate){string hit;if(cache.TryGetValue(key,out hit))return hit;}
  string result;
  try{result=Parse(requester(text,target),target,text);}
  catch(Exception e){
   if(!(e is WebException||e is IOException||e is InvalidOperationException||e is ArgumentException||e is FormatException||e is InvalidCastException||e is IndexOutOfRangeException||e is NotSupportedException))throw;
   DiagnosticLog.Write("translation failed: "+e.GetType().Name+": "+e.Message);
   error=e.Message;
   return null;
  }
  lock(gate){
   if(!cache.ContainsKey(key)){
    if(cacheOrder.Count>=CacheCapacity)cache.Remove(cacheOrder.Dequeue());
    cache[key]=result;cacheOrder.Enqueue(key);
   }
  }
  return result;
 }
 internal static string Parse(string json,string target,string original){
  var root=new JavaScriptSerializer {MaxJsonLength=4*1024*1024}.DeserializeObject(json) as object[];
  if(root==null||root.Length==0)throw new FormatException("unexpected translation response");
  string detected=root.Length>2?root[2] as string:null;
  if(TranslationLanguages.SameLanguage(detected,target))return null;
  var segments=root[0] as object[];
  if(segments==null)return null;
  var builder=new StringBuilder();
  foreach(var item in segments){var segment=item as object[];if(segment!=null&&segment.Length>0)builder.Append(segment[0] as string);}
  string translated=builder.ToString();
  if(translated.Length==0||string.Equals(translated,original,StringComparison.Ordinal))return null;
  return translated;
 }
 static string Request(string text,string target){
  ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
  // POST keeps notification text out of the URL (and out of proxy/server URL logs).
  var request=(HttpWebRequest)WebRequest.Create(Endpoint+Uri.EscapeDataString(target));
  request.Method="POST";request.ContentType="application/x-www-form-urlencoded; charset=UTF-8";
  request.Timeout=request.ReadWriteTimeout=TimeoutMilliseconds;request.UserAgent="GlassNotification";
  byte[] payload=Encoding.UTF8.GetBytes("q="+Uri.EscapeDataString(text));
  request.ContentLength=payload.Length;
  using(var stream=request.GetRequestStream())stream.Write(payload,0,payload.Length);
  using(var response=(HttpWebResponse)request.GetResponse())
  using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8))return reader.ReadToEnd();
 }
}
}
