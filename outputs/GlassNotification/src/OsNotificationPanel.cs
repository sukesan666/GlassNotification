using System;
using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Collections.Generic;
namespace Glass {
public sealed class OsNotificationPanel : StackPanel,IDisposable {
 readonly Window owner;readonly NotificationController controller;readonly TextBlock status;readonly Button listen,register,test,restore;readonly CheckBox banners,sounds;
 readonly DispatcherTimer timer,watchdogTimer;readonly NotificationFeed feed=new NotificationFeed(30);readonly OsNotificationPreferences preferences;
 readonly Func<bool> registrar;readonly Func<ISystemNotificationSource> sourceFactory;readonly Func<DateTime> utcNow;readonly string dataFolder;readonly bool allowSelfRestart;
 readonly INotificationSenderFilterStore senderFilters;readonly TextBlock senderFilterStatus;readonly StackPanel senderFilterRows;readonly Dictionary<string,CheckBox> senderChecks=new Dictionary<string,CheckBox>(StringComparer.Ordinal);readonly Dictionary<string,string> senderNames=new Dictionary<string,string>(StringComparer.Ordinal);
 internal event Action<SystemNotification> NotificationArrived;
 internal event Action<string> IntegrationNotice;
 internal event Action SelfRestartRequested;
 SystemNotification imageWaiting;DateTime imageDeadline;
 SystemNotification TakeWithImages(){
  if(imageWaiting==null){imageWaiting=feed.Take();imageDeadline=utcNow().AddSeconds(2.5);}
  if(imageWaiting==null)return null;
  if(!source.TryAttachImages(imageWaiting)&&utcNow()<imageDeadline)return null;
  var result=imageWaiting;imageWaiting=null;return result;
 }
 ISystemNotificationSource source;FileStream ownership;readonly string ownershipPath;bool active,connected,readHealthy,suppressionInitialized,readInFlight,externalChangeSignaled,disposed,registering,syncing,paused,pollingSuspended,wantActive;DateTime nextCard,nextPreferences,notReadySince,accessPendingSince,nextReadUtc,nextFailureRetryUtc,lastSuccessfulReadUtc,activeSinceUtc,nextHeartbeatLogUtc;int consecutiveFailures,accessDeniedCount,wakePending,restartAttempts,lastRestartDelay,heartbeatReadCount,consecutiveFailedRestarts;DispatcherTimer startRetryTimer;const int MaxConsecutiveFailures=5;const int MaxAccessDeniedCount=60;const int MaxRestartBackoffSeconds=60;const int NotReadyTimeoutSeconds=30;const int AccessPendingTimeoutSeconds=30;const double IdlePollSeconds=3.0;const int HeartbeatIntervalMinutes=15;const int StaleReadWatchdogSeconds=90;const int MaxFailedRestartsBeforeSelfRestart=3;const int SelfRestartCooldownMinutes=15;
 internal bool IsPollingSuspended {get{return pollingSuspended;}}
 internal bool IsReadHealthy {get{return readHealthy;}}
 internal bool IsWantActive {get{return wantActive;}}
 internal bool HasPendingRestart {get{return startRetryTimer!=null&&startRetryTimer.IsEnabled;}}
 internal bool IsTimerRunning {get{return timer.IsEnabled;}}
 internal void RunPendingRestartForTest(){if(startRetryTimer!=null)startRetryTimer.Stop();if(!disposed&&wantActive&&!active&&!registering)Start(true);}
 internal void StopTimerForTest(){timer.Stop();}
 bool ShouldSuppressOsNotifications {get{return !disposed&&wantActive&&active&&connected&&readHealthy&&!pollingSuspended&&(banners.IsChecked==true||sounds.IsChecked==true);}}
 public OsNotificationPanel(Window window,NotificationController target):this(window,target,SystemNotificationSource.Register,null){}
 public OsNotificationPanel(Window window,NotificationController target,Func<bool> registerAction):this(window,target,registerAction,null){}
 internal OsNotificationPanel(Window window,NotificationController target,Func<bool> registerAction,INotificationSenderFilterStore filters):this(window,target,registerAction,filters,null,null,null,null,true){}
 internal OsNotificationPanel(Window window,NotificationController target,Func<bool> registerAction,INotificationSenderFilterStore filters,Func<ISystemNotificationSource> createSource,INotificationPreferenceStore preferenceStore,string folderPath,Func<DateTime> clock,bool enableSelfRestart){owner=window;controller=target;registrar=registerAction;sourceFactory=createSource??delegate{return new SystemNotificationSource();};utcNow=clock??delegate{return DateTime.UtcNow;};allowSelfRestart=enableSelfRestart;
  Margin=new Thickness(0,16,0,12);Children.Add(new TextBlock {Text="Windows・アプリ通知の連動設定",FontWeight=FontWeights.SemiBold});
  register=AddButton("Windows通知の連動版を開く","OsRegister");listen=AddButton("通知の連動を開始","OsListen");
  banners=AddCheck("Windows標準の通知バナーを非表示にする","OsBanners");sounds=AddCheck("Windows標準の通知音を鳴らさない","OsSounds");
  restore=AddButton("Windowsの通知設定を元に戻す","OsRestore");test=new Button {Visibility=Visibility.Collapsed};owner.RegisterName("OsTest",test);
  status=new TextBlock {Text="連動は停止中です。初回はWindowsの「通知へのアクセス」許可が必要です。",TextWrapping=TextWrapping.Wrap,FontSize=11,Margin=new Thickness(0,6,0,0)};Children.Add(status);
  Children.Add(new TextBlock {Text="Windowsのアクションセンター（通知履歴）には通知を残します。通知バナーの抑制を設定すると、Glassカードとの二重表示を防ぎます。",TextWrapping=TextWrapping.Wrap,FontSize=11,Foreground=Brushes.Gray,Margin=new Thickness(0,8,0,0)});
  dataFolder=string.IsNullOrWhiteSpace(folderPath)?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassNotification.OSLink"):folderPath;
  senderFilters=filters??new NotificationSenderFilterStore(Path.Combine(dataFolder,"notification-filters.json"));
  senderFilterStatus=new TextBlock {Text=senderFilters.ErrorMessage??"新しい通知元は許可されます。受信開始後に一覧へ表示します。",TextWrapping=TextWrapping.Wrap,FontSize=11,Foreground=Brushes.Gray,Margin=new Thickness(0,8,0,4)};
  Children.Add(new TextBlock {Text="通知元フィルター",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,0)});Children.Add(senderFilterStatus);
  senderFilterRows=new StackPanel();var senderScroll=new ScrollViewer {Content=senderFilterRows,MaxHeight=180,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Children.Add(senderScroll);
  foreach(string savedId in senderFilters.RuleIds())EnsureSenderRow(savedId,savedId);
  if(senderFilters.IsAvailable&&senderChecks.Count>0)SetSenderStatus("通知元ごとに表示を許可またはブロックできます。");
  string path=Path.Combine(dataFolder,"os-notifications-recovery.json");preferences=new OsNotificationPreferences(preferenceStore??new WindowsNotificationPreferenceStore(),path);ownershipPath=Path.Combine(dataFolder,"preferences.lock");
  timer=new DispatcherTimer(DispatcherPriority.Background) {Interval=TimeSpan.FromMilliseconds(250)};timer.Tick+=delegate {Tick();};
  watchdogTimer=new DispatcherTimer(DispatcherPriority.Background) {Interval=TimeSpan.FromSeconds(15)};watchdogTimer.Tick+=delegate {CheckWatchdog();};watchdogTimer.Start();
  listen.Click+=delegate {if(active||wantActive)Stop("通知の連動を停止しました。");else Start();};
  register.Click+=delegate {Register();};
  banners.Checked+=PreferencesChanged;banners.Unchecked+=PreferencesChanged;sounds.Checked+=PreferencesChanged;sounds.Unchecked+=PreferencesChanged;
  restore.Click+=delegate {try{if(!Acquire())return;preferences.Restore();suppressionInitialized=true;SetChecks(false,false);SetStatus("Windowsの通知設定を元に戻しました。");}catch(Exception e){Error("通知設定を戻せませんでした",e);}};
  test.Click+=delegate {try{SystemNotificationSource.SendTest();SetStatus("確認用のテスト通知を送信しました。Glassカードが届くことを確認してください。");}catch(Exception e){Error("確認用通知を送れませんでした",e);}};
  Loaded+=delegate {if(disposed||active||wantActive||registering)return;try{if(preferences.Recoverable&&TryAcquireQuietly()){preferences.Restore();SetStatus("前回の一時設定を元に戻しました。連動は停止中です。");}}catch(Exception e){Error("前回のChrome設定を戻せませんでした",e);}};
 }
 Button AddButton(string label,string name){var button=new Button {Content=label,Margin=new Thickness(0,6,0,0),Padding=new Thickness(9,6,9,6),HorizontalContentAlignment=HorizontalAlignment.Left};owner.RegisterName(name,button);Children.Add(button);return button;}
 CheckBox AddCheck(string label,string name){var check=new CheckBox {Content=label,Margin=new Thickness(0,8,0,0)};owner.RegisterName(name,check);Children.Add(check);return check;}
 string CurrentLanguage {get{var controlWindow=owner as ControlWindow;return controlWindow==null?UiLocalization.Language:controlWindow.CurrentSettings.Language;}}
 void SetStatus(string value){status.Text=UiLocalization.Translate(value,CurrentLanguage);}
 void SetSenderStatus(string value){senderFilterStatus.Text=UiLocalization.Translate(value,CurrentLanguage);}
 internal void ApplyLanguage(){UiLocalization.Apply(this,CurrentLanguage);UpdateControls();}
 bool TryAcquireQuietly(){if(ownership!=null)return true;try{Directory.CreateDirectory(Path.GetDirectoryName(ownershipPath));ownership=new FileStream(ownershipPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);return true;}catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}}
 bool Acquire(){if(ownership!=null)return true;try{Directory.CreateDirectory(Path.GetDirectoryName(ownershipPath));ownership=new FileStream(ownershipPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);return true;}catch(IOException){SetStatus("通知連動の処理中です。少し待ってから再試行してください。");return false;}catch(Exception e){Error("通知の連動を開始できませんでした",e);return false;}}
 void RestorePreferencesIfOwned(string reason){if(!preferences.Recoverable)return;if(!TryAcquireQuietly())return;preferences.Restore();if(!string.IsNullOrEmpty(reason))DiagnosticLog.Write(reason);}
 void SyncOsPreferences(){if(ShouldSuppressOsNotifications){if(Acquire())preferences.Apply(banners.IsChecked==true,sounds.IsChecked==true);}else{RestorePreferencesIfOwned(null);}}
 void Start(){wantActive=true;restartAttempts=0;consecutiveFailedRestarts=0;Start(false);}
 void Start(bool autoRetry){if(disposed)return;if(!Acquire()){DiagnosticLog.Write("integration start waiting for preferences lock");if(wantActive&&!disposed)ScheduleRestart();UpdateControls();return;}StopStartRetry();try{
   ChromeNotificationActivator.WarmUp();
   NotificationResourceCache.EnsureDefaultWatcher();
   if(preferences.Recoverable){preferences.Restore();SetStatus("通知アクセスを確認しています。");}
   source=sourceFactory();source.ImagesReady+=NotifyExternalChange;int access=source.Access(true);active=true;connected=access==1;readHealthy=false;readInFlight=false;externalChangeSignaled=true;consecutiveFailures=0;accessDeniedCount=0;notReadySince=DateTime.MinValue;accessPendingSince=DateTime.MinValue;nextReadUtc=DateTime.MinValue;nextFailureRetryUtc=DateTime.MinValue;lastSuccessfulReadUtc=DateTime.MinValue;activeSinceUtc=utcNow();feed.Reset();imageWaiting=null;nextCard=DateTime.MinValue;
   TrySubscribeSource();
   if(connected){
    SetStatus("通知へのアクセスを確認しています。");
   }else{
    SetStatus(access==-1?"Windowsの「設定 > システム > 通知」で通知へのアクセスを許可してください。":"通知へのアクセスを確認しています。");
   }
   if(!pollingSuspended||registering||access==-1)timer.Start();
   UpdateControls();
  }catch(Exception e){
   if(source!=null){source.ImagesReady-=NotifyExternalChange;source.Dispose();source=null;}
   active=false;connected=false;readHealthy=false;readInFlight=false;
   DiagnosticLog.Write("integration start failed: "+e.GetType().Name+": "+e.Message);
   try{RestorePreferencesIfOwned("restored OS notification banners after start failure");}catch{}
   if(wantActive&&!disposed){
    ScheduleRestart();
    SetStatus("通知連動を再試行しています… ("+lastRestartDelay+"秒後)");
   }else{
    Error("通知の連動を開始できませんでした",e);
   }
   UpdateControls();
  }}
 // Exponential backoff restart: a transient WPN/Explorer failure must not
 // leave integration stopped until the user notices and restarts it manually.
 void ScheduleRestart(){
  if(disposed||!wantActive)return;
  int delay=3;
  for(int i=0;i<restartAttempts&&delay<MaxRestartBackoffSeconds;i++)delay=Math.Min(MaxRestartBackoffSeconds,delay*2);
  lastRestartDelay=delay;
  restartAttempts++;
  DiagnosticLog.Write("integration restart scheduled in "+delay+"s (attempt "+restartAttempts+")");
  if(startRetryTimer==null){
   startRetryTimer=new DispatcherTimer(DispatcherPriority.Background);
   startRetryTimer.Tick+=delegate{
    if(startRetryTimer!=null)startRetryTimer.Stop();
    if(!disposed&&wantActive&&!active&&!registering)Start(true);
   };
  }
  startRetryTimer.Stop();
  startRetryTimer.Interval=TimeSpan.FromSeconds(delay);
  startRetryTimer.Start();
 }
 void StopStartRetry(){if(startRetryTimer!=null)startRetryTimer.Stop();}
 void NotifyIntegration(string message){var handler=IntegrationNotice;if(handler!=null)try{handler(UiLocalization.Translate(message,CurrentLanguage));}catch{}}
 bool CanTriggerSelfRestart(){
  try{
   string stampPath=Path.Combine(dataFolder,"last-self-restart.txt");
   if(File.Exists(stampPath)){
    long ticks;
    if(long.TryParse(File.ReadAllText(stampPath).Trim(),out ticks)){
     var last=new DateTime(ticks,DateTimeKind.Utc);
     if((utcNow()-last).TotalMinutes<SelfRestartCooldownMinutes)return false;
    }
   }
  }catch{}
  return true;
 }
 void RecordSelfRestart(){
  try{
   Directory.CreateDirectory(dataFolder);
   File.WriteAllText(Path.Combine(dataFolder,"last-self-restart.txt"),utcNow().Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
  }catch{}
 }
 // Tear down like Stop, but keep the user's intent and restart with backoff.
 void RestartLater(string message){
  consecutiveFailedRestarts++;
  DiagnosticLog.Write("integration restarting: "+message);
  NotifyIntegration("通知の連動に問題が発生したため、自動で再開します。");
  StopCore(message,false);
  if(allowSelfRestart&&consecutiveFailedRestarts>=MaxFailedRestartsBeforeSelfRestart&&SelfRestartRequested!=null&&CanTriggerSelfRestart()){
   RecordSelfRestart();
   DiagnosticLog.Write("integration process self-restart triggered after "+consecutiveFailedRestarts+" failed restart cycles");
   wantActive=false;StopStartRetry();
   if(ownership!=null){ownership.Dispose();ownership=null;}
   UpdateControls();
   try{SelfRestartRequested();}catch{}
   return;
  }
  ScheduleRestart();
  UpdateControls();
 }
 internal void HandleSystemResume(string reason){
  if(disposed)return;
  DiagnosticLog.Write("system resume ("+reason+"); active="+active+" wantActive="+wantActive);
  if(!wantActive||registering)return;
  if(!active){restartAttempts=0;StopStartRetry();Start(true);return;}
  // The listener and its subscription may not survive sleep/session changes;
  // recreate them and re-baseline the feed so existing notifications are not replayed.
  readHealthy=false;readInFlight=false;externalChangeSignaled=true;nextReadUtc=DateTime.MinValue;nextFailureRetryUtc=DateTime.MinValue;lastSuccessfulReadUtc=DateTime.MinValue;activeSinceUtc=utcNow();
  try{RestorePreferencesIfOwned("system resume; temporarily restored OS notification banners until read succeeds");}catch{}
  try{if(source!=null)source.Reset();}catch{}
  TrySubscribeSource();
  feed.Reset();imageWaiting=null;notReadySince=DateTime.MinValue;accessPendingSince=DateTime.MinValue;consecutiveFailures=0;accessDeniedCount=0;
  if(!pollingSuspended)timer.Start();
 }
 internal void StartIntegration(){if(disposed||active||registering||wantActive)return;wantActive=true;restartAttempts=0;consecutiveFailedRestarts=0;Start(true);}
 void TrySubscribeSource(){
  if(disposed||source==null||owner==null)return;
  try{var hwnd=new System.Windows.Interop.WindowInteropHelper(owner).Handle;if(hwnd!=IntPtr.Zero)source.Subscribe(hwnd,0x8058);}catch{}
 }
 internal void NotifyExternalChange(){
  if(disposed||!active)return;
  externalChangeSignaled=true;
  if(pollingSuspended)return;
  if(System.Threading.Interlocked.CompareExchange(ref wakePending,1,0)!=0)return;
  owner.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
   System.Threading.Interlocked.Exchange(ref wakePending,0);
   if(!disposed&&active&&!pollingSuspended)Tick();
  }));
 }
 internal void RemoveFromActionCenter(uint notificationId){
  if(disposed||!active||!connected||source==null||notificationId==0)return;
  try{source.RemoveNotification(notificationId);}catch{}
 }
 internal void SetPollingSuspended(bool value){
  if(disposed||pollingSuspended==value)return;
  pollingSuspended=value;
  if(pollingSuspended){
   if(!registering)timer.Stop();
   readInFlight=false;notReadySince=DateTime.MinValue;
   try{if(preferences.Recoverable)RestorePreferencesIfOwned("integration polling suspended; temporarily restored OS notification banners");}catch{}
  }else{
   externalChangeSignaled=true;nextReadUtc=DateTime.MinValue;
   if(active){
    try{SyncOsPreferences();}catch{}
    timer.Start();
   }else if(registering){
    timer.Start();
   }else if(wantActive&&(startRetryTimer==null||!startRetryTimer.IsEnabled)){
    ScheduleRestart();
   }
  }
 }
 internal void CheckWatchdog(){
  if(disposed)return;
  try{
   if(!ShouldSuppressOsNotifications&&preferences.Recoverable){
    RestorePreferencesIfOwned("watchdog restored OS notification banners (active="+active+" connected="+connected+" healthy="+readHealthy+" suspended="+pollingSuspended+")");
   }
  }catch{}
  if(!wantActive||registering)return;
  if(!active){
   if(startRetryTimer==null||!startRetryTimer.IsEnabled){
    DiagnosticLog.Write("watchdog resuming stopped integration");
    ScheduleRestart();
   }
   return;
  }
  if(!pollingSuspended){
   if(!timer.IsEnabled){
    DiagnosticLog.Write("watchdog restarted stopped polling timer");
    timer.Start();
   }
   DateTime baseline=lastSuccessfulReadUtc!=DateTime.MinValue?lastSuccessfulReadUtc:activeSinceUtc;
   if(baseline!=DateTime.MinValue&&(utcNow()-baseline).TotalSeconds>=StaleReadWatchdogSeconds){
    DiagnosticLog.Write("watchdog detected stale notification reader ("+(int)(utcNow()-baseline).TotalSeconds+"s without snapshot); restarting");
    RestartLater("連動中に問題が発生したため、自動で再開します。");
   }
  }
 }
 internal void RunTickForTest(){Tick();}
 void HandleReadFailure(string detail){
  readInFlight=false;notReadySince=DateTime.MinValue;consecutiveFailures++;
  bool wasHealthy=readHealthy;readHealthy=false;
  try{RestorePreferencesIfOwned(wasHealthy?"restored OS notification banners while integration recovers":null);}catch{}
  DiagnosticLog.Write("integration read failed ("+consecutiveFailures+"/"+MaxConsecutiveFailures+"): "+detail);
  if(consecutiveFailures>=MaxConsecutiveFailures){
   RestartLater("連動中に問題が発生したため、自動で再開します。");
   return;
  }
  try{if(source!=null)source.Reset();}catch{}
  TrySubscribeSource();
  int retryDelay=Math.Min(16,1<<(consecutiveFailures-1));
  nextFailureRetryUtc=utcNow().AddSeconds(retryDelay);
  SetStatus("通知連動を再試行しています… ("+consecutiveFailures+"/"+MaxConsecutiveFailures+")");
 }
 void Tick(){if(disposed)return;try{
   DateTime now=utcNow();
   if(registering){if(registrar()){registering=false;if(pollingSuspended||!active)timer.Stop();SetStatus("登録しました。連動版を開きます。");LaunchLinkedApp();UpdateControls();}if(pollingSuspended||!active)return;}
   if(!active||source==null)return;
   int access=source.Access(false);
   if(access==-1){
    if(accessPendingSince==DateTime.MinValue)accessPendingSince=now;
    else if((now-accessPendingSince).TotalSeconds>=AccessPendingTimeoutSeconds){
     DiagnosticLog.Write("notification access request pending too long; resetting source");
     accessPendingSince=DateTime.MinValue;
     try{source.Reset();}catch{}
     TrySubscribeSource();
    }
    return;
   }
   accessPendingSince=DateTime.MinValue;
   if(access!=1){
    if(connected||readHealthy){connected=false;readHealthy=false;try{RestorePreferencesIfOwned("restored OS notification banners because notification access is unavailable");}catch{}}
    accessDeniedCount++;
    if(accessDeniedCount>=MaxAccessDeniedCount){
     RestartLater("通知アクセスが許可されていないため、自動で再開します。Chromeの「通知アクセス」設定を確認してください。");
    }
    return;
   }
   accessDeniedCount=0;
   if(!connected){
    connected=true;
    TrySubscribeSource();
    UpdateControls();
   }
   if(pollingSuspended){timer.Stop();return;}
   IList<SystemNotification> snapshot=null;
   bool shouldRead=now>=nextFailureRetryUtc&&(readInFlight||!readHealthy||externalChangeSignaled||now>=nextReadUtc);
   if(shouldRead){
    snapshot=source.Read();
    if(snapshot==null){
     readInFlight=true;
     // Read returns null while the native async read is in flight. If that
     // operation hangs (sleep/WPN restart), no exception ever arrives, so
     // watch the duration and reset the source instead of staying silent.
     if(notReadySince==DateTime.MinValue)notReadySince=now;
     else if((now-notReadySince).TotalSeconds>=NotReadyTimeoutSeconds){
      HandleReadFailure("notification read not ready for "+NotReadyTimeoutSeconds+"s");
      return;
     }
    }else{
     readInFlight=false;externalChangeSignaled=false;nextReadUtc=now.AddSeconds(IdlePollSeconds);
     notReadySince=DateTime.MinValue;consecutiveFailures=0;nextFailureRetryUtc=DateTime.MinValue;lastSuccessfulReadUtc=now;
     if(!readHealthy){
      readHealthy=true;consecutiveFailedRestarts=0;
      if(restartAttempts>0){DiagnosticLog.Write("integration recovered after "+restartAttempts+" restart attempt(s) (count="+snapshot.Count+")");NotifyIntegration("通知の連動が復旧しました。");restartAttempts=0;}
      else DiagnosticLog.Write("integration active: first snapshot read ok (count="+snapshot.Count+")");
      heartbeatReadCount=1;nextHeartbeatLogUtc=now.AddMinutes(HeartbeatIntervalMinutes);
      SetStatus("アプリ・システム通知の受信を開始しました。");
      if(!suppressionInitialized&&banners.IsChecked!=true&&sounds.IsChecked!=true&&!preferences.Recoverable)SetChecks(true,true);
      suppressionInitialized=true;
      UpdateControls();
      try{SyncOsPreferences();}
      catch(Exception ex){Error("標準通知の抑制設定を反映できませんでした",ex);}
     }else{
      heartbeatReadCount++;
      if(now>=nextHeartbeatLogUtc){
       DiagnosticLog.Write("integration heartbeat: ok (reads="+heartbeatReadCount+", inActionCenter="+snapshot.Count+", suppressed="+preferences.Recoverable+")");
       heartbeatReadCount=0;nextHeartbeatLogUtc=now.AddMinutes(HeartbeatIntervalMinutes);
      }
     }
    }
   }
   if(snapshot!=null){
    if(imageWaiting!=null){bool present=false;foreach(var item in snapshot){if(item.Id==imageWaiting.Id){present=true;if(imageWaiting.AppIcon==null&&item.AppIcon!=null)imageWaiting.AppIcon=item.AppIcon;}}if(!present||!senderFilters.IsAllowed(imageWaiting.SenderId))imageWaiting=null;}
    UpdateSenderList(snapshot);var arrivingImages=new List<SystemNotification>();
    feed.Observe(snapshot,delegate(SystemNotification n){return senderFilters.IsAllowed(n.SenderId);},arrivingImages.Add);
    foreach(var pending in feed.Pending)source.TryAttachImages(pending);
    source.CaptureImages(arrivingImages,feed.Pending,imageWaiting);
   }
   if(paused){SystemNotification pausedNotification;while((pausedNotification=TakeWithImages())!=null)if(NotificationArrived!=null)NotificationArrived(pausedNotification);}
   else{
    int shownInTick=0;
    while(controller==null||controller.HasAvailableSlot){
     var n=TakeWithImages();if(n==null)break;
     if(senderFilters.IsAllowed(n.SenderId)){
      if(NotificationArrived!=null)NotificationArrived(n);
      if(controller!=null)controller.ShowNotification(n,shownInTick==0);
      shownInTick++;
      SetStatus("届いた通知をカードに表示しました。");
     }
    }
   }
   if(ShouldSuppressOsNotifications&&now>=nextPreferences){
    nextPreferences=now.AddSeconds(30);
    try{SyncOsPreferences();}
    catch(Exception ex){Error("標準通知の抑制設定を反映できませんでした",ex);}
   }
  }catch(Exception e){
   if(registering){
    registering=false;
    Stop("Chrome連動版の登録に失敗しました。");
    Error("Chromeに登録できませんでした",e);
    return;
   }
   HandleReadFailure(e.GetType().Name+": "+e.Message);
  }}
 void PreferencesChanged(object sender,RoutedEventArgs args){if(syncing||disposed)return;suppressionInitialized=true;try{if(ShouldSuppressOsNotifications){if(!Acquire())return;preferences.Apply(banners.IsChecked==true,sounds.IsChecked==true);SetStatus("標準通知の抑制設定を反映しました。");}else{RestorePreferencesIfOwned(null);}}catch(Exception e){Error("標準通知の抑制設定を反映できませんでした",e);}finally{UpdateControls();}}
 void SetChecks(bool banner,bool sound){syncing=true;try{banners.IsChecked=banner;sounds.IsChecked=sound;}finally{syncing=false;}}
 void UpdateSenderList(IEnumerable<SystemNotification> notifications){
  int previousCount=senderChecks.Count;
  foreach(var notification in notifications){
   string id=notification.SenderId;if(string.IsNullOrWhiteSpace(id))continue;
   EnsureSenderRow(id,string.IsNullOrWhiteSpace(notification.App)?id:notification.App);
  }
  if(senderFilters.IsAvailable&&senderChecks.Count!=previousCount){
   SetSenderStatus(senderChecks.Count==0?"受信を開始すると、見つかった通知元がここに表示されます。":"通知元ごとに表示を許可またはブロックできます。");
   if(ShouldSuppressOsNotifications){
    try{SyncOsPreferences();}
    catch(Exception ex){Error("標準通知の抑制設定を反映できませんでした",ex);}
   }
  }
 }
 void EnsureSenderRow(string id,string app){
  CheckBox check;
  if(!senderChecks.TryGetValue(id,out check)){
   check=new CheckBox {Tag=id,Margin=new Thickness(0,3,0,3),Foreground=Brushes.DimGray,IsEnabled=senderFilters.IsAvailable};
   var controlWindow=owner as ControlWindow;if(controlWindow!=null)controlWindow.ApplyTheme(check);
   check.Checked+=SenderFilterChanged;check.Unchecked+=SenderFilterChanged;senderChecks.Add(id,check);senderFilterRows.Children.Add(check);
  }
  senderNames[id]=app;check.Content=UiLocalization.Translate(app+" — 通知を表示",CurrentLanguage);check.ToolTip=id;
  bool allowed=senderFilters.IsAllowed(id);if(check.IsChecked!=allowed){syncing=true;try{check.IsChecked=allowed;}finally{syncing=false;}}
 }
 internal void ObserveSenders(IEnumerable<SystemNotification> notifications){UpdateSenderList(notifications);}
 void SenderFilterChanged(object sender,RoutedEventArgs args){
  if(syncing||disposed)return;var check=(CheckBox)sender;string id=(string)check.Tag;bool allowed=check.IsChecked==true;
  try{senderFilters.SetAllowed(id,allowed);feed.FilterPending(delegate(SystemNotification n){return senderFilters.IsAllowed(n.SenderId);});if(imageWaiting!=null&&!senderFilters.IsAllowed(imageWaiting.SenderId))imageWaiting=null;if(source!=null)source.RetainImages(feed.Pending,imageWaiting);SetSenderStatus((allowed?"許可":"ブロック")+"を保存しました： "+senderNames[id]);}
  catch(Exception e){syncing=true;try{check.IsChecked=senderFilters.IsAllowed(id);}finally{syncing=false;}SetSenderStatus("通知元フィルターを保存できませんでした。"+e.Message);}
 }
 public void SetPaused(bool value){if(disposed||paused==value)return;paused=value;if(paused){feed.DiscardPending();imageWaiting=null;if(source!=null)source.RetainImages(feed.Pending,null);}}
 void Stop(string message){wantActive=false;consecutiveFailedRestarts=0;StopStartRetry();DiagnosticLog.Write("integration stopped: "+message);StopCore(message,true);UpdateControls();}
 void StopCore(string message,bool clearChecks){active=false;connected=false;readHealthy=false;readInFlight=false;consecutiveFailures=0;accessDeniedCount=0;notReadySince=DateTime.MinValue;accessPendingSince=DateTime.MinValue;nextReadUtc=DateTime.MinValue;nextFailureRetryUtc=DateTime.MinValue;lastSuccessfulReadUtc=DateTime.MinValue;activeSinceUtc=DateTime.MinValue;timer.Stop();if(source!=null){source.ImagesReady-=NotifyExternalChange;source.Dispose();source=null;}feed.Reset();imageWaiting=null;try{if(ownership!=null)preferences.Restore();if(clearChecks){suppressionInitialized=false;SetChecks(false,false);}SetStatus(message);}catch(Exception e){Error("Chrome通知設定の停止処理に失敗しました",e);}}
 void UpdateControls(){banners.IsEnabled=sounds.IsEnabled=!registering;test.IsEnabled=connected;listen.IsEnabled=!registering;listen.Content=UiLocalization.Translate(active||wantActive?"通知の連動を停止":"通知の連動を開始",CurrentLanguage);register.IsEnabled=!active&&!registering;restore.IsEnabled=!active||preferences.Recoverable;}
 internal const string LinkedExecutableName="GlassNotification.Linked.exe";
 internal static ProcessStartInfo LinkedAppStartInfo(string registeredAppId,string baseDirectory){
  return string.IsNullOrWhiteSpace(registeredAppId)?new ProcessStartInfo(Path.Combine(baseDirectory,LinkedExecutableName)){UseShellExecute=true}:new ProcessStartInfo("explorer.exe","shell:AppsFolder\\"+registeredAppId){UseShellExecute=true};
 }
 static void LaunchLinkedApp(){Process.Start(LinkedAppStartInfo(SystemNotificationSource.RegisteredAppId(),AppDomain.CurrentDomain.BaseDirectory));}
 // Registration finishes asynchronously: a false result means "still running", so keep polling from Tick.
 void Register(){if(active||registering||disposed)return;try{registering=true;SetStatus("Chromeに連動版を登録しています…");UpdateControls();if(registrar()){registering=false;SetStatus("登録しました。連動版を開きます。");LaunchLinkedApp();UpdateControls();}else timer.Start();}catch(Exception e){registering=false;timer.Stop();SetStatus("Chrome連動版の登録に失敗しました。");Error("Chrome連動版の登録に失敗しました",e);UpdateControls();}}
 void Error(string message,Exception e){SetStatus(UiLocalization.Translate(message,CurrentLanguage)+"。"+(e is InvalidOperationException||e is InvalidDataException||e is IOException?e.Message:e is System.Runtime.InteropServices.COMException?e.Message:UiLocalization.Translate("Chrome通知連動時に問題が発生しました。",CurrentLanguage)));}
 public void Dispose(){if(disposed)return;watchdogTimer.Stop();Stop("通知の連動を終了しました。");disposed=true;IntegrationNotice=null;SelfRestartRequested=null;if(preferences.Recoverable&&ownership!=null)MessageBox.Show(UiLocalization.Translate("Chromeの通知設定を完全に元に戻すには、通知アクセスの許可を手動で解除してください。",CurrentLanguage),UiLocalization.Translate("Glass Notification",CurrentLanguage),MessageBoxButton.OK,MessageBoxImage.Information);if(ownership!=null){ownership.Dispose();ownership=null;}}
 }
}
