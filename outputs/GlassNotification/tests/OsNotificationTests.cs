using System;
using System.IO;
using System.Collections.Generic;
namespace Glass {
public static partial class Tests {
 sealed class PreferenceMemory : INotificationPreferenceStore {
  public Dictionary<string,int> Values=new Dictionary<string,int>();public string[] Senders=new[]{"Sender.A","Sender.B"};public string Fail;public bool FailRestore;
  public string[] ListSenders(){return Senders;}
  public int? Read(string key,string name){int value;return Values.TryGetValue(key+"|"+name,out value)?(int?)value:null;}
  public void Write(string key,string name,int? value){if(Fail==key||(FailRestore&&key=="Sender.A"&&value==1))throw new IOException("injected write failure");if(value.HasValue)Values[key+"|"+name]=value.Value;else Values.Remove(key+"|"+name);}
 }
 static void OsNotificationTests(string folder){
  RegisteredAppActivationTests(folder);
  var store=new PreferenceMemory();store.Values["Sender.A|ShowBanner"]=1;store.Values["|NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND"]=1;
  string path=Path.Combine(folder,"os-recovery.json");var prefs=new OsNotificationPreferences(store,path);
  prefs.Apply(true,true);Check(store.Read("Sender.A","ShowBanner")==0&&store.Read("Sender.B","ShowBanner")==0&&store.Read("","NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND")==0,"OS banner/sound suppression keeps reception untouched");
  Check(File.Exists(path)&&prefs.Recoverable,"durable recovery journal exists before OS changes");
  prefs.Apply(true,true);new OsNotificationPreferences(store,path).Restore();Check(store.Read("Sender.A","ShowBanner")==1&&store.Read("Sender.B","ShowBanner")==null&&store.Read("","NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND")==1,"restart recovery restores original values and original absence");
  prefs=new OsNotificationPreferences(store,path);prefs.Apply(true,false);store.Write("Sender.A","ShowBanner",7);prefs.Restore();Check(store.Read("Sender.A","ShowBanner")==7,"restore preserves subsequent external user changes");
  prefs=new OsNotificationPreferences(store,path);store.Fail="Sender.B";bool failed=false;try{prefs.Apply(true,true);}catch(IOException){failed=true;}store.Fail=null;prefs.Restore();Check(failed&&store.Read("Sender.A","ShowBanner")==7&&store.Read("","NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND")==1,"partial mutation failure is reversible");
  prefs=new OsNotificationPreferences(store,folder);failed=false;try{prefs.Apply(true,true);}catch(IOException){failed=true;}Check(failed&&store.Read("Sender.A","ShowBanner")==7,"journal persistence failure prevents mutations");
  File.WriteAllText(path,"{\"Version\":1,\"Changes\":[{\"Key\":\"evil\\\\nested\",\"Name\":\"Enabled\",\"Exists\":false,\"Original\":0}]}");
  failed=false;try{new OsNotificationPreferences(store,path).Restore();}catch(InvalidDataException){failed=true;}Check(failed,"recovery rejects paths and values outside notification preferences");File.Delete(path);
  store.Senders=new[]{"Microsoft.Edge!chrome-extension://example/"};prefs=new OsNotificationPreferences(store,path);prefs.Apply(true,false);Check(store.Read(store.Senders[0],"ShowBanner")==0,"browser extension notification IDs with forward slashes are valid registry sender names");prefs.Restore();Check(store.Read(store.Senders[0],"ShowBanner")==null,"browser extension sender original absence is restored");
  store.Senders=new[]{"Sender.A","Sender.B"};prefs=new OsNotificationPreferences(store,path);prefs.Apply(true,true);prefs.Apply(false,true);
  Check(store.Read("Sender.A","ShowBanner")==7&&store.Read("Sender.B","ShowBanner")==null&&store.Read("","NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND")==0&&prefs.Recoverable,"turning banner suppression off restores banners while sound suppression stays active and recoverable");
  prefs.Apply(false,false);Check(store.Read("","NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND")==1&&store.Read("Sender.A","ShowBanner")==7&&store.Read("Sender.B","ShowBanner")==null,"turning both suppressions off restores every original value");prefs.Restore();Check(!prefs.Recoverable,"restore removes the recovery journal once everything is back");
  store.Senders=new[]{"Sender.A","Sender.B"};store.Write("Sender.A","ShowBanner",1);store.Fail="Sender.B";store.FailRestore=true;prefs=new OsNotificationPreferences(store,path);string failure="";try{prefs.Apply(true,false);}catch(IOException e){failure=e.Message;}Check(failure.Contains("復元")&&prefs.Recoverable,"failed rollback is explicitly reported and keeps recovery data");store.Fail=null;store.FailRestore=false;prefs.Restore();Check(store.Read("Sender.A","ShowBanner")==1,"retry restores settings after rollback failure is resolved");
  OsNotificationIntegrationResilienceTests(folder);
 }
 sealed class FakeNotificationSource : ISystemNotificationSource {
  public event Action ImagesReady;
  public int AccessValue=1;
  public Func<IList<SystemNotification>> OnRead;
  public int ReadCalls,ResetCalls,DisposeCalls;
  public int Access(bool request){return AccessValue;}
  public IList<SystemNotification> Read(){ReadCalls++;return OnRead==null?new List<SystemNotification>():OnRead();}
  public void RemoveNotification(uint id){}
  public void Subscribe(IntPtr hwnd,uint message){}
  public void CaptureImages(IEnumerable<SystemNotification> arriving,IEnumerable<SystemNotification> pending,SystemNotification waiting){}
  public void RetainImages(IEnumerable<SystemNotification> pending,SystemNotification waiting){}
  public bool TryAttachImages(SystemNotification notification){return true;}
  public void Reset(){ResetCalls++;}
  public void Dispose(){DisposeCalls++;}
  public void RaiseImagesReady(){if(ImagesReady!=null)ImagesReady();}
 }
 static void OsNotificationIntegrationResilienceTests(string folder){
  string prevLog=DiagnosticLog.OverridePath;
  string logPath=Path.Combine(folder,"resilience-diagnostic.log");
  DiagnosticLog.OverridePath=logPath;
  try{
   // 1. No premature banner suppression; immediate restore on 0x800705B4; auto re-suppress on recovery.
   string d1=Path.Combine(folder,"res1");Directory.CreateDirectory(d1);
   var store=new PreferenceMemory();store.Values["Sender.A|ShowBanner"]=1;store.Values["|NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND"]=1;
   DateTime now=new DateTime(2026,12,17,2,0,0,DateTimeKind.Utc);
   FakeNotificationSource fake=null;
   bool throwTimeout=true;
   IList<SystemNotification> nextSnap=new List<SystemNotification>{new SystemNotification {Id=1,SenderId="SecretSenderApp",App="SecretAppName",Title="SecretTitleXYZ",Body="SecretBodyXYZ",Created=now}};
   Func<ISystemNotificationSource> factory=delegate{
    fake=new FakeNotificationSource {
     AccessValue=1,
     OnRead=delegate{if(throwTimeout)throw new System.Runtime.InteropServices.COMException("timeout",unchecked((int)0x800705B4));return nextSnap;}
    };
    return fake;
   };
   var host=new System.Windows.Window();System.Windows.NameScope.SetNameScope(host,new System.Windows.NameScope());
   var arrived=new List<SystemNotification>();
   var panel=new OsNotificationPanel(host,null,delegate{return false;},new NotificationSenderFilterStore(Path.Combine(d1,"filters.json")),factory,store,d1,delegate{return now;},false);
   panel.NotificationArrived+=arrived.Add;
   try{
    panel.StartIntegration();
    Check(store.Read("Sender.A","ShowBanner")==1&&!File.Exists(Path.Combine(d1,"os-notifications-recovery.json")),"Start must not suppress banners before the first snapshot read succeeds");
    panel.RunTickForTest();
    Check(store.Read("Sender.A","ShowBanner")==1&&!panel.IsReadHealthy,"0x800705B4 timeout on initial read keeps Windows banners active");
    now=now.AddSeconds(2);throwTimeout=false;
    panel.RunTickForTest();
    Check(panel.IsReadHealthy&&store.Read("Sender.A","ShowBanner")==0&&store.Read("","NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND")==0,"first successful snapshot enables healthy state and suppresses banners/sounds");
    string logText=File.ReadAllText(logPath);
    Check(logText.Contains("first snapshot read ok (count=1)"),"first successful read is recorded in diagnostic log");
    // Next read fails with 0x800705B4 -> banners must restore immediately while checkboxes stay checked.
    now=now.AddSeconds(4);throwTimeout=true;
    panel.RunTickForTest();
    Check(!panel.IsReadHealthy&&store.Read("Sender.A","ShowBanner")==1&&store.Read("","NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND")==1,"first read timeout immediately restores Windows banners and sounds");
    Check(((System.Windows.Controls.CheckBox)host.FindName("OsBanners")).IsChecked==true&&((System.Windows.Controls.CheckBox)host.FindName("OsSounds")).IsChecked==true,"temporary failure preserves user suppression checkboxes");
    // 2. notReadySince is reset after COMException: next in-flight (null) read gets full 30s window.
    int resetsBefore=fake.ResetCalls;
    now=now.AddSeconds(2);
    fake.OnRead=delegate{return null;};
    panel.RunTickForTest();
    now=now.AddSeconds(20);
    panel.RunTickForTest();
    Check(fake.ResetCalls==resetsBefore,"after a COMException, the next in-flight read is not prematurely reset before 30s");
    now=now.AddSeconds(11);
    panel.RunTickForTest();
    Check(fake.ResetCalls==resetsBefore+1,"in-flight read resets once full 30s NotReadyTimeoutSeconds elapses");
    // Recovery re-suppresses banners and delivers new notifications.
    now=now.AddSeconds(10);
    nextSnap=new List<SystemNotification>{
     new SystemNotification {Id=1,SenderId="SecretSenderApp",App="SecretAppName",Title="SecretTitleXYZ",Body="SecretBodyXYZ",Created=now},
     new SystemNotification {Id=2,SenderId="SecretSenderApp",App="SecretAppName",Title="SecretTitle2",Body="SecretBody2",Created=now}
    };
    fake.OnRead=delegate{return nextSnap;};
    panel.RunTickForTest();
    Check(panel.IsReadHealthy&&store.Read("Sender.A","ShowBanner")==0&&arrived.Count==1&&arrived[0].Id==2,"recovery re-applies banner suppression and forwards newly arrived notifications");
    // 3. Settings mode (SetPollingSuspended) restores banners and re-applies on resume.
    panel.SetPollingSuspended(true);
    Check(store.Read("Sender.A","ShowBanner")==1&&((System.Windows.Controls.CheckBox)host.FindName("OsBanners")).IsChecked==true,"suspending polling for settings mode restores Windows banners without clearing checkboxes");
    panel.SetPollingSuspended(false);
    Check(store.Read("Sender.A","ShowBanner")==0,"resuming active mode re-applies banner suppression");
    // 6. Idle throttling, NotifyExternalChange wakeup, and 15-minute heartbeat (no PII in log).
    int readsBeforeIdle=fake.ReadCalls;
    panel.RunTickForTest();
    Check(fake.ReadCalls==readsBeforeIdle+1,"resume triggers an immediate read");
    readsBeforeIdle=fake.ReadCalls;
    now=now.AddMilliseconds(500);panel.RunTickForTest();
    now=now.AddMilliseconds(500);panel.RunTickForTest();
    Check(fake.ReadCalls==readsBeforeIdle,"idle ticks within 3s do not hammer WPN with Read calls");
    panel.NotifyExternalChange();
    panel.RunTickForTest();
    Check(fake.ReadCalls==readsBeforeIdle+1,"NotifyExternalChange wakes an immediate Read even within the idle window");
    now=now.AddMinutes(16);
    panel.RunTickForTest();
    logText=File.ReadAllText(logPath);
    Check(logText.Contains("integration heartbeat: ok"),"periodic heartbeat is logged after 15 minutes of healthy reads");
    Check(!logText.Contains("SecretTitle")&&!logText.Contains("SecretBody")&&!logText.Contains("SecretSenderApp")&&!logText.Contains("SecretAppName"),"diagnostic log never records notification titles, bodies or sender names");
    // 5. Watchdog rescues stopped timer and stale reader (90s).
    panel.StopTimerForTest();
    panel.CheckWatchdog();
    Check(panel.IsTimerRunning,"watchdog restarts a stopped polling timer while active");
    now=now.AddSeconds(95);
    panel.CheckWatchdog();
    Check(!panel.IsReadHealthy&&store.Read("Sender.A","ShowBanner")==1&&panel.HasPendingRestart,"watchdog detects stale reader after 90s, restores banners and schedules restart");
   }finally{panel.Dispose();host.Close();}

   // 4. Startup preferences.lock contention does not silently abandon wantActive.
   string d2=Path.Combine(folder,"res2");Directory.CreateDirectory(d2);
   var store2=new PreferenceMemory();store2.Values["Sender.A|ShowBanner"]=1;
   var host2=new System.Windows.Window();System.Windows.NameScope.SetNameScope(host2,new System.Windows.NameScope());
   var panel2=new OsNotificationPanel(host2,null,delegate{return false;},new NotificationSenderFilterStore(Path.Combine(d2,"filters.json")),delegate{return new FakeNotificationSource {AccessValue=1};},store2,d2,delegate{return now;},false);
   try{
    using(new FileStream(Path.Combine(d2,"preferences.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
     panel2.StartIntegration();
     Check(panel2.IsWantActive&&panel2.HasPendingRestart,"startup lock contention keeps wantActive and schedules retry instead of silently dying");
    }
    panel2.RunPendingRestartForTest();
    panel2.RunTickForTest();
    Check(panel2.IsReadHealthy&&store2.Read("Sender.A","ShowBanner")==0,"after preferences.lock is released, retry starts integration and suppresses banners");
   }finally{panel2.Dispose();host2.Close();}

   // 5b. Watchdog restores orphaned os-notifications-recovery.json when stopped.
   string d3=Path.Combine(folder,"res3");Directory.CreateDirectory(d3);
   var store3=new PreferenceMemory();store3.Values["Sender.A|ShowBanner"]=1;
   new OsNotificationPreferences(store3,Path.Combine(d3,"os-notifications-recovery.json")).Apply(true,false);
   Check(store3.Read("Sender.A","ShowBanner")==0,"orphaned suppression precondition");
   var host3=new System.Windows.Window();System.Windows.NameScope.SetNameScope(host3,new System.Windows.NameScope());
   var panel3=new OsNotificationPanel(host3,null,delegate{return false;},new NotificationSenderFilterStore(Path.Combine(d3,"filters.json")),delegate{return new FakeNotificationSource();},store3,d3,delegate{return now;},false);
   try{
    panel3.CheckWatchdog();
    Check(store3.Read("Sender.A","ShowBanner")==1&&!File.Exists(Path.Combine(d3,"os-notifications-recovery.json")),"watchdog restores orphaned OS notification banners when integration is stopped");
   }finally{panel3.Dispose();host3.Close();}

   // 7. Process self-restart after 3 consecutive failed restart cycles + 15-minute cooldown.
   string d4=Path.Combine(folder,"res4");Directory.CreateDirectory(d4);
   var store4=new PreferenceMemory();store4.Values["Sender.A|ShowBanner"]=1;
   int selfRestarts=0;
   Func<ISystemNotificationSource> alwaysFail=delegate{return new FakeNotificationSource {AccessValue=1,OnRead=delegate{throw new System.Runtime.InteropServices.COMException("timeout",unchecked((int)0x800705B4));}};};
   var host4=new System.Windows.Window();System.Windows.NameScope.SetNameScope(host4,new System.Windows.NameScope());
   var panel4=new OsNotificationPanel(host4,null,delegate{return false;},new NotificationSenderFilterStore(Path.Combine(d4,"filters.json")),alwaysFail,store4,d4,delegate{return now;},true);
   panel4.SelfRestartRequested+=delegate{selfRestarts++;};
   try{
    panel4.StartIntegration();
    for(int cycle=0;cycle<3;cycle++){
     for(int attempt=0;attempt<5;attempt++){now=now.AddSeconds(20);panel4.RunTickForTest();}
     if(cycle<2)panel4.RunPendingRestartForTest();
    }
    Check(selfRestarts==1&&store4.Read("Sender.A","ShowBanner")==1,"3 consecutive failed restart cycles trigger process self-restart with banners restored");
    bool lockFree=false;
    using(new FileStream(Path.Combine(d4,"preferences.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){lockFree=true;}
    Check(lockFree,"self-restart releases preferences.lock before launching replacement process");
    // A second failure wave within 15 minutes must be throttled by cooldown.
    panel4.StartIntegration();
    for(int cycle=0;cycle<3;cycle++){
     for(int attempt=0;attempt<5;attempt++){now=now.AddSeconds(20);panel4.RunTickForTest();}
     if(cycle<2)panel4.RunPendingRestartForTest();
    }
    Check(selfRestarts==1&&panel4.HasPendingRestart,"self-restart cooldown prevents repeat process restarts within 15 minutes");
   }finally{panel4.Dispose();host4.Close();}
  }finally{DiagnosticLog.OverridePath=prevLog;}
 }
 static void RegisteredAppActivationTests(string folder){
  using(var source=new SystemNotificationSource()){source.Reset();source.Reset();}
  string appId="GlassNotification.OSLink_example!App";
  string firstDirectory=Path.Combine(folder,"portable-original"),movedDirectory=Path.Combine(folder,"portable moved elsewhere");
  var registered=OsNotificationPanel.LinkedAppStartInfo(appId,firstDirectory);
  Check(registered.FileName=="explorer.exe"&&registered.Arguments=="shell:AppsFolder\\"+appId&&registered.UseShellExecute,"registered application launches through its installed AppsFolder identity");
  var moved=OsNotificationPanel.LinkedAppStartInfo(appId,movedDirectory);
  Check(moved.FileName==registered.FileName&&moved.Arguments==registered.Arguments,"moving the portable folder does not change registered application activation");
  foreach(string absent in new[]{null,"","   "}){
   var fallback=OsNotificationPanel.LinkedAppStartInfo(absent,movedDirectory);
   Check(fallback.FileName==Path.Combine(movedDirectory,"GlassNotification.Linked.exe")&&string.IsNullOrEmpty(fallback.Arguments)&&fallback.UseShellExecute,"unregistered legacy identity falls back to the linked executable: "+absent);
  }
 }
}
}
