using System;
using System.Collections.Generic;
namespace Glass {
public static partial class Tests {
 sealed class TranslatorLog : INotificationTranslator {
  public readonly List<string> Targets=new List<string>();public readonly List<Action> Pending=new List<Action>();public readonly List<Action> Failures=new List<Action>();
  public void Translate(SystemNotification n,string target,Action<SystemNotification,NotificationTranslation> completed){
   Targets.Add(target);
   Pending.Add(delegate{completed(n,new NotificationTranslation {Target=target,Title=target+":"+n.Title,Body=target+":"+n.Body});});
   Failures.Add(delegate{completed(n,new NotificationTranslation {Target=target});});
  }
 }
 static partial void TranslationTests(string path){
  // Settings: off by default, unknown targets fall back, and choices persist.
  var defaults=new AppSettings();
  Check(!defaults.TranslationEnabled&&defaults.TranslationLanguage=="ja","translation is off by default and targets Japanese");
  Check(new AppSettings {TranslationLanguage="xx"}.Normalize().TranslationLanguage=="ja"&&new AppSettings {TranslationLanguage="ZH-cn"}.Normalize().TranslationLanguage=="zh-CN","unknown translation targets fall back and codes are canonicalized");
  string warning;
  Check(SettingsStore.Save(path,new AppSettings {TranslationEnabled=true,TranslationLanguage="en"},out warning),"save translation settings");
  var loaded=SettingsStore.Load(path,out warning);
  Check(loaded.TranslationEnabled&&loaded.TranslationLanguage=="en","translation settings restore from settings");
  System.IO.File.WriteAllText(path,"{\"Width\":480}");loaded=SettingsStore.Load(path,out warning);
  Check(!loaded.TranslationEnabled&&loaded.TranslationLanguage=="ja","old settings files keep translation off");

  // Response parsing.
  Check(GoogleNotificationTranslator.Parse("[[[\"こんにちは\",\"Hello\",null,null,1],[\"世界\",\"world\",null,null,1]],null,\"en\"]","ja","Hello world")=="こんにちは世界","segments are joined into the translation");
  Check(GoogleNotificationTranslator.Parse("[[[\"こんにちは\",\"こんにちは\",null,null,1]],null,\"ja\"]","ja","こんにちは")==null,"text already in the target language is not translated");
  Check(GoogleNotificationTranslator.Parse("[[[\"Hi\",\"Hello\",null,null,1]],null,\"en-US\"]","en","Hello")==null,"regional variants of the target count as the same language");
  Check(GoogleNotificationTranslator.Parse("[[[\"你好\",\"Hello\",null,null,1]],null,\"zh-TW\"]","zh-CN","Hello")=="你好","traditional Chinese is still translated to simplified Chinese");

  // Requests: empty text skipped, results cached, failures are non-fatal and always complete.
  int requests=0;
  var translator=new GoogleNotificationTranslator(delegate(string text,string target){
   requests++;
   if(text=="fail")throw new System.Net.WebException("offline");
   if(text=="boom")throw new NullReferenceException("unexpected");
   return "[[[\"訳\",\""+text+"\",null,null,1]],null,\"en\"]";
  });
  Check(translator.TranslateText("  ","ja")==null&&requests==0,"blank text is not sent");
  Check(translator.TranslateText("Hello","ja")=="訳"&&translator.TranslateText("Hello","ja")=="訳"&&requests==1,"repeated text uses the cache");
  Check(translator.TranslateText("fail","ja")==null,"request failures leave the original text");
  string failure=null;translator.Failed+=delegate(string e){failure=e;};
  foreach(string bad in new[]{"fail","boom"}){
   failure=null;
   var failing=new SystemNotification {Title=bad,Body=""};NotificationTranslation outcome=null;
   translator.Translate(failing,"ja",delegate(SystemNotification n,NotificationTranslation r){outcome=r;});
   for(int i=0;i<300&&outcome==null;i++)System.Threading.Thread.Sleep(10);
   Check(outcome!=null&&!outcome.HasText&&failure!=null&&failing.TranslatedTo==null,"failed translation ("+bad+") still completes, reports the error and leaves the notification unchanged");
  }
  var ok=new SystemNotification {Title="Hello",Body="World"};NotificationTranslation success=null;
  translator.Translate(ok,"ja",delegate(SystemNotification n,NotificationTranslation r){success=r;});
  for(int i=0;i<300&&success==null;i++)System.Threading.Thread.Sleep(10);
  Check(success!=null&&success.Target=="ja"&&success.Title=="訳"&&ok.TranslatedTo==null,"the translator returns the result without modifying the notification");

  // Controller: original first, translated text when it arrives, nothing when disabled.
  var view=new ViewLog();var log=new TranslatorLog();
  var controller=new NotificationController(view,new SoundLog(),new ScheduleLog(),delegate(AppSettings s){return s;},delegate(AppSettings s){},delegate{});
  controller.Translator=log;
  var n1=new SystemNotification {Id=1,App="App",Title="Hello",Body="World"};
  controller.ShowNotification(n1,false);
  Check(log.Targets.Count==0&&!n1.ShowTranslation,"disabled translation sends nothing");
  controller.UpdateSettings(new AppSettings {TranslationEnabled=true,TranslationLanguage="ja"});
  Check(log.Targets.Count==1&&log.Targets[0]=="ja","enabling translation translates the visible card");
  var m=new SystemNotification {Id=2,App="App",Title="Good",Body="Night"};
  controller.ShowNotification(m,false);
  Check(ReferenceEquals(view.Notification,m)&&!m.ShowTranslation&&log.Targets.Count==2,"card shows the original while translation is pending");
  controller.ShowNotification(m,false);
  Check(log.Targets.Count==2,"showing the same notification again while its translation is pending sends no duplicate request");
  log.Pending[1]();
  Check(ReferenceEquals(view.Notification,m)&&m.ShowTranslation&&m.TranslatedTitle=="ja:Good"&&m.Title=="Good"&&m.TranslationLabel=="翻訳","translated text replaces the card content and keeps the original");
  log.Pending[0]();
  Check(ReferenceEquals(view.Notification,m)&&m.TranslatedTitle=="ja:Good","a late translation for a replaced notification does not overwrite the card");
  controller.UpdateSettings(new AppSettings {TranslationEnabled=false,TranslationLanguage="ja"});
  Check(ReferenceEquals(view.Notification,m)&&!m.ShowTranslation,"disabling translation restores the original text");
  controller.UpdateSettings(new AppSettings {TranslationEnabled=true,TranslationLanguage="ja"});
  Check(m.ShowTranslation&&log.Targets.Count==2,"cached translation for the same target is reused");

  // Switching targets while a request is in flight: the late result for the old target must not win.
  controller.UpdateSettings(new AppSettings {TranslationEnabled=true,TranslationLanguage="en"});
  Check(!m.ShowTranslation&&log.Targets.Count==3&&log.Targets[2]=="en","changing the target requests a new translation");
  controller.UpdateSettings(new AppSettings {TranslationEnabled=true,TranslationLanguage="ko"});
  Check(log.Targets.Count==4&&log.Targets[3]=="ko","switching again requests the newest target");
  log.Pending[3]();log.Pending[2]();
  Check(m.ShowTranslation&&m.TranslatedTo=="ko"&&m.TranslatedTitle=="ko:Good","a late result for an abandoned target does not replace the current translation");

  // A failed request clears its in-flight mark so the notification can be retried.
  var f=new SystemNotification {Id=3,App="App",Title="Retry",Body="Me"};
  controller.ShowNotification(f,false);int before=log.Targets.Count;
  log.Failures[before-1]();
  Check(!f.ShowTranslation&&f.TranslatedTo==null,"a failed translation leaves the original text");
  controller.ShowNotification(f,false);
  Check(log.Targets.Count==before+1,"a notification can be translated again after a failure");
  controller.Dispose();

  // Every card showing the notification is updated, not only the one that requested it.
  var v0=new ViewLog();var v1=new ViewLog();var multiLog=new TranslatorLog();
  var multi=new NotificationController(new INotificationView[]{v0,v1},new SoundLog(),new ScheduleLog(),delegate(AppSettings s){return s;},delegate(AppSettings s){},delegate{});
  multi.Translator=multiLog;multi.UpdateSettings(new AppSettings {TranslationEnabled=true,TranslationLanguage="ja"});
  var shared=new SystemNotification {Id=4,App="App",Title="Shared",Body="Card"};
  multi.ShowNotification(shared,false);multi.ShowNotification(shared,false);
  Check(ReferenceEquals(v0.Notification,shared)&&ReferenceEquals(v1.Notification,shared),"the same notification is on both cards");
  multiLog.Pending[multiLog.Pending.Count-1]();
  Check(shared.ShowTranslation&&ReferenceEquals(v0.Notification,shared)&&ReferenceEquals(v1.Notification,shared)&&v0.SetCount>=2&&v1.SetCount>=2,"both cards receive the translation");
  multi.Dispose();
 }
}
}
