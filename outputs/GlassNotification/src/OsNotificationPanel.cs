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
 readonly DispatcherTimer timer;readonly NotificationFeed feed=new NotificationFeed(30);readonly OsNotificationPreferences preferences;
 readonly Func<bool> registrar;
 readonly INotificationSenderFilterStore senderFilters;readonly TextBlock senderFilterStatus;readonly StackPanel senderFilterRows;readonly Dictionary<string,CheckBox> senderChecks=new Dictionary<string,CheckBox>(StringComparer.Ordinal);readonly Dictionary<string,string> senderNames=new Dictionary<string,string>(StringComparer.Ordinal);
 internal event Action<SystemNotification> NotificationArrived;
 internal event Action<string> IntegrationNotice;
 SystemNotification imageWaiting;DateTime imageDeadline;
 SystemNotification TakeWithImages(){
  if(imageWaiting==null){imageWaiting=feed.Take();imageDeadline=DateTime.UtcNow.AddSeconds(2.5);}
  if(imageWaiting==null)return null;
  if(!source.TryAttachImages(imageWaiting)&&DateTime.UtcNow<imageDeadline)return null;
  var result=imageWaiting;imageWaiting=null;return result;
 }
 SystemNotificationSource source;FileStream ownership;readonly string ownershipPath;bool active,connected,disposed,registering,syncing,paused,pollingSuspended,wantActive;DateTime nextCard,nextPreferences,notReadySince,accessPendingSince;int consecutiveFailures,accessDeniedCount,wakePending,restartAttempts,lastRestartDelay;DispatcherTimer startRetryTimer;const int MaxConsecutiveFailures=20;const int MaxAccessDeniedCount=60;const int MaxRestartBackoffSeconds=60;const int NotReadyTimeoutSeconds=15;const int AccessPendingTimeoutSeconds=30;
 internal bool IsPollingSuspended {get{return pollingSuspended;}}
 public OsNotificationPanel(Window window,NotificationController target):this(window,target,SystemNotificationSource.Register,null){}
 public OsNotificationPanel(Window window,NotificationController target,Func<bool> registerAction):this(window,target,registerAction,null){}
 internal OsNotificationPanel(Window window,NotificationController target,Func<bool> registerAction,INotificationSenderFilterStore filters){owner=window;controller=target;registrar=registerAction;
  Margin=new Thickness(0,16,0,12);Children.Add(new TextBlock {Text="Windows・アプリ通知の連動設定",FontWeight=FontWeights.SemiBold});
  register=AddButton("Windows通知の連動版を開く","OsRegister");listen=AddButton("通知の連動を開始","OsListen");
  banners=AddCheck("Windows標準の通知バナーを非表示にする","OsBanners");sounds=AddCheck("Windows標準の通知音を鳴らさない","OsSounds");
  restore=AddButton("Windowsの通知設定を元に戻す","OsRestore");test=new Button {Visibility=Visibility.Collapsed};owner.RegisterName("OsTest",test);
  status=new TextBlock {Text="連動は停止中です。初回はWindowsの「通知へのアクセス」許可が必要です。",TextWrapping=TextWrapping.Wrap,FontSize=11,Margin=new Thickness(0,6,0,0)};Children.Add(status);
  Children.Add(new TextBlock {Text="Windowsのアクションセンター（通知履歴）には通知を残します。通知バナーの抑制を設定すると、Glassカードとの二重表示を防ぎます。",TextWrapping=TextWrapping.Wrap,FontSize=11,Foreground=Brushes.Gray,Margin=new Thickness(0,8,0,0)});
  string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassNotification.OSLink");
  senderFilters=filters??new NotificationSenderFilterStore(Path.Combine(folder,"notification-filters.json"));
  senderFilterStatus=new TextBlock {Text=senderFilters.ErrorMessage??"新しい通知元は許可されます。受信開始後に一覧へ表示します。",TextWrapping=TextWrapping.Wrap,FontSize=11,Foreground=Brushes.Gray,Margin=new Thickness(0,8,0,4)};
  Children.Add(new TextBlock {Text="通知元フィルター",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,0)});Children.Add(senderFilterStatus);
  senderFilterRows=new StackPanel();var senderScroll=new ScrollViewer {Content=senderFilterRows,MaxHeight=180,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Children.Add(senderScroll);
  foreach(string savedId in senderFilters.RuleIds())EnsureSenderRow(savedId,savedId);
  if(senderFilters.IsAvailable&&senderChecks.Count>0)SetSenderStatus("通知元ごとに表示を許可またはブロックできます。");
  string path=Path.Combine(folder,"os-notifications-recovery.json");preferences=new OsNotificationPreferences(new WindowsNotificationPreferenceStore(),path);ownershipPath=Path.Combine(folder,"preferences.lock");
  timer=new DispatcherTimer(DispatcherPriority.Background) {Interval=TimeSpan.FromMilliseconds(250)};timer.Tick+=delegate {Tick();};
  listen.Click+=delegate {if(active||wantActive)Stop("通知の連動を停止しました。");else Start();};
  register.Click+=delegate {Register();};
  banners.Checked+=PreferencesChanged;banners.Unchecked+=PreferencesChanged;sounds.Checked+=PreferencesChanged;sounds.Unchecked+=PreferencesChanged;
  restore.Click+=delegate {try{if(!Acquire())return;preferences.Restore();SetChecks(false,false);SetStatus("Windowsの通知設定を元に戻しました。");}catch(Exception e){Error("通知設定を戻せませんでした",e);}};
  test.Click+=delegate {try{SystemNotificationSource.SendTest();SetStatus("確認用のテスト通知を送信しました。Glassカードが届くことを確認してください。");}catch(Exception e){Error("確認用通知を送れませんでした",e);}};
  Loaded+=delegate {if(disposed||active||registering)return;try{if(preferences.Recoverable&&Acquire()){preferences.Restore();SetStatus("前回の一時設定を元に戻しました。連動は停止中です。");}}catch(Exception e){Error("前回のChrome設定を戻せませんでした",e);}};
 }
 Button AddButton(string label,string name){var button=new Button {Content=label,Margin=new Thickness(0,6,0,0),Padding=new Thickness(9,6,9,6),HorizontalContentAlignment=HorizontalAlignment.Left};owner.RegisterName(name,button);Children.Add(button);return button;}
 CheckBox AddCheck(string label,string name){var check=new CheckBox {Content=label,Margin=new Thickness(0,8,0,0)};owner.RegisterName(name,check);Children.Add(check);return check;}
 string CurrentLanguage {get{var controlWindow=owner as ControlWindow;return controlWindow==null?UiLocalization.Language:controlWindow.CurrentSettings.Language;}}
 void SetStatus(string value){status.Text=UiLocalization.Translate(value,CurrentLanguage);}
 void SetSenderStatus(string value){senderFilterStatus.Text=UiLocalization.Translate(value,CurrentLanguage);}
 internal void ApplyLanguage(){UiLocalization.Apply(this,CurrentLanguage);UpdateControls();}
 bool Acquire(){if(ownership!=null)return true;try{Directory.CreateDirectory(Path.GetDirectoryName(ownershipPath));ownership=new FileStream(ownershipPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);return true;}catch(IOException){SetStatus("通知連動の処理中です。少し待ってから再試行してください。");return false;}catch(Exception e){Error("通知の連動を開始できませんでした",e);return false;}}
 void Start(){wantActive=true;restartAttempts=0;Start(false);}
 void Start(bool autoRetry){if(disposed||!Acquire())return;StopStartRetry();try{
   ChromeNotificationActivator.WarmUp();
   NotificationResourceCache.EnsureDefaultWatcher();
   if(preferences.Recoverable){preferences.Restore();SetStatus("通知アクセスを確認しています。");}
   source=new SystemNotificationSource();source.ImagesReady+=NotifyExternalChange;int access=source.Access(true);active=true;connected=access==1;consecutiveFailures=0;accessDeniedCount=0;notReadySince=DateTime.MinValue;accessPendingSince=DateTime.MinValue;feed.Reset();imageWaiting=null;nextCard=DateTime.MinValue;
   TrySubscribeSource();
   if(connected){
    if(restartAttempts>0){DiagnosticLog.Write("integration recovered after "+restartAttempts+" restart attempt(s)");NotifyIntegration("通知の連動が復旧しました。");}
    restartAttempts=0;
    SetStatus("アプリ・システム通知の受信を開始しました。");
    if(banners.IsChecked!=true&&sounds.IsChecked!=true&&!preferences.Recoverable)SetChecks(true,true);
    preferences.Apply(banners.IsChecked==true,sounds.IsChecked==true);
   }else{
    SetStatus(access==-1?"Windowsの「設定 > システム > 通知」で通知へのアクセスを許可してください。":"通知へのアクセスを確認しています。");
   }
   if(!pollingSuspended||registering||access==-1)timer.Start();
   UpdateControls();
  }catch(Exception e){
   if(source!=null){source.ImagesReady-=NotifyExternalChange;source.Dispose();source=null;}
   active=false;connected=false;
   DiagnosticLog.Write("integration start failed: "+e.GetType().Name+": "+e.Message);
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
 // Tear down like Stop, but keep the user's intent and restart with backoff.
 void RestartLater(string message){
  DiagnosticLog.Write("integration restarting: "+message);
  NotifyIntegration("通知の連動に問題が発生したため、自動で再開します。");
  StopCore(message);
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
  try{if(source!=null)source.Reset();}catch{}
  TrySubscribeSource();
  feed.Reset();imageWaiting=null;notReadySince=DateTime.MinValue;accessPendingSince=DateTime.MinValue;consecutiveFailures=0;accessDeniedCount=0;
  if(!pollingSuspended)timer.Start();
 }
 internal void StartIntegration(){if(disposed||active||registering||wantActive)return;wantActive=true;restartAttempts=0;Start(true);}
 void TrySubscribeSource(){
  if(disposed||source==null||owner==null)return;
  try{var hwnd=new System.Windows.Interop.WindowInteropHelper(owner).Handle;if(hwnd!=IntPtr.Zero)source.Subscribe(hwnd,0x8058);}catch{}
 }
 internal void NotifyExternalChange(){
  if(disposed||!active||pollingSuspended)return;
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
  }else{
   if(active||registering)timer.Start();
  }
 }
 void Tick(){if(disposed)return;try{
   if(registering){if(registrar()){registering=false;if(pollingSuspended||!active)timer.Stop();SetStatus("登録しました。連動版を開きます。");LaunchLinkedApp();UpdateControls();}if(pollingSuspended||!active)return;}
   if(!active||source==null)return;
   int access=source.Access(false);
   if(access==-1){
    if(accessPendingSince==DateTime.MinValue)accessPendingSince=DateTime.UtcNow;
    else if((DateTime.UtcNow-accessPendingSince).TotalSeconds>=AccessPendingTimeoutSeconds){
     DiagnosticLog.Write("notification access request pending too long; resetting source");
     accessPendingSince=DateTime.MinValue;
     try{source.Reset();}catch{}
     TrySubscribeSource();
    }
    return;
   }
   accessPendingSince=DateTime.MinValue;
   if(access!=1){
    accessDeniedCount++;
    if(accessDeniedCount>=MaxAccessDeniedCount){
     RestartLater("通知アクセスが許可されていないため、自動で再開します。Chromeの「通知アクセス」設定を確認してください。");
    }
    return;
   }
   accessDeniedCount=0;
   if(!connected){
    connected=true;
    if(restartAttempts>0){DiagnosticLog.Write("integration recovered after "+restartAttempts+" restart attempt(s)");NotifyIntegration("通知の連動が復旧しました。");restartAttempts=0;}
    TrySubscribeSource();
    SetStatus("アプリ・システム通知の受信を開始しました。");
    UpdateControls();
    try{
     if(banners.IsChecked!=true&&sounds.IsChecked!=true&&!preferences.Recoverable)SetChecks(true,true);
     if(Acquire())preferences.Apply(banners.IsChecked==true,sounds.IsChecked==true);
    }catch(Exception ex){
     Error("標準通知の抑制設定を反映できませんでした",ex);
    }
   }
   if(pollingSuspended){timer.Stop();return;}
   var snapshot=source.Read();
   if(snapshot==null){
    // Read returns null while the native async read is in flight. If that
    // operation hangs (sleep/WPN restart), no exception ever arrives, so
    // watch the duration and reset the source instead of staying silent.
    if(notReadySince==DateTime.MinValue)notReadySince=DateTime.UtcNow;
    else if((DateTime.UtcNow-notReadySince).TotalSeconds>=NotReadyTimeoutSeconds){
     notReadySince=DateTime.MinValue;
     consecutiveFailures++;
     DiagnosticLog.Write("notification read not ready for "+NotReadyTimeoutSeconds+"s; resetting source (failure "+consecutiveFailures+"/"+MaxConsecutiveFailures+")");
     try{source.Reset();}catch{}
     TrySubscribeSource();
     if(consecutiveFailures>=MaxConsecutiveFailures){RestartLater("連動中に問題が発生したため、自動で再開します。");return;}
     SetStatus("通知連動を再試行しています… ("+consecutiveFailures+"/"+MaxConsecutiveFailures+")");
    }
   }else{
    notReadySince=DateTime.MinValue;
    consecutiveFailures=0;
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
   if(connected&&DateTime.UtcNow>=nextPreferences){
    nextPreferences=DateTime.UtcNow.AddSeconds(30);
    if(banners.IsChecked==true||sounds.IsChecked==true){
     try{if(Acquire())preferences.Apply(banners.IsChecked==true,sounds.IsChecked==true);}
     catch(Exception ex){Error("標準通知の抑制設定を反映できませんでした",ex);}
    }
   }
  }catch(Exception e){
   if(registering){
    registering=false;
    Stop("Chrome連動版の登録に失敗しました。");
    Error("Chromeに登録できませんでした",e);
    return;
   }
   consecutiveFailures++;
   DiagnosticLog.Write("integration tick failed ("+consecutiveFailures+"/"+MaxConsecutiveFailures+"): "+e.GetType().Name+": "+e.Message);
   if(consecutiveFailures>=MaxConsecutiveFailures){
    RestartLater("連動中に問題が発生したため、自動で再開します。");
   }else{
    try{if(source!=null)source.Reset();}catch{}
    TrySubscribeSource();
    SetStatus("通知連動を再試行しています… ("+consecutiveFailures+"/"+MaxConsecutiveFailures+")");
   }
  }}
 void PreferencesChanged(object sender,RoutedEventArgs args){if(syncing||disposed)return;try{if(!Acquire())return;preferences.Apply(banners.IsChecked==true,sounds.IsChecked==true);SetStatus("標準通知の抑制設定を反映しました。");}catch(Exception e){Error("標準通知の抑制設定を反映できませんでした",e);}finally{UpdateControls();}}
 void SetChecks(bool banner,bool sound){syncing=true;try{banners.IsChecked=banner;sounds.IsChecked=sound;}finally{syncing=false;}}
 void UpdateSenderList(IEnumerable<SystemNotification> notifications){
  int previousCount=senderChecks.Count;
  foreach(var notification in notifications){
   string id=notification.SenderId;if(string.IsNullOrWhiteSpace(id))continue;
   EnsureSenderRow(id,string.IsNullOrWhiteSpace(notification.App)?id:notification.App);
  }
  if(senderFilters.IsAvailable&&senderChecks.Count!=previousCount){
   SetSenderStatus(senderChecks.Count==0?"受信を開始すると、見つかった通知元がここに表示されます。":"通知元ごとに表示を許可またはブロックできます。");
   if(connected&&(banners.IsChecked==true||sounds.IsChecked==true)){
    try{if(Acquire())preferences.Apply(banners.IsChecked==true,sounds.IsChecked==true);}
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
 void Stop(string message){wantActive=false;StopStartRetry();DiagnosticLog.Write("integration stopped: "+message);StopCore(message);UpdateControls();}
 void StopCore(string message){active=false;connected=false;consecutiveFailures=0;accessDeniedCount=0;notReadySince=DateTime.MinValue;accessPendingSince=DateTime.MinValue;timer.Stop();if(source!=null){source.ImagesReady-=NotifyExternalChange;source.Dispose();source=null;}feed.Reset();imageWaiting=null;try{if(ownership!=null)preferences.Restore();SetChecks(false,false);SetStatus(message);}catch(Exception e){Error("Chrome通知設定の停止処理に失敗しました",e);}}
 void UpdateControls(){banners.IsEnabled=sounds.IsEnabled=!registering;test.IsEnabled=connected;listen.IsEnabled=!registering;listen.Content=UiLocalization.Translate(active||wantActive?"通知の連動を停止":"通知の連動を開始",CurrentLanguage);register.IsEnabled=!active&&!registering;restore.IsEnabled=!active||preferences.Recoverable;}
 internal const string LinkedExecutableName="GlassNotification.Linked.exe";
 internal static ProcessStartInfo LinkedAppStartInfo(string registeredAppId,string baseDirectory){
  return string.IsNullOrWhiteSpace(registeredAppId)?new ProcessStartInfo(Path.Combine(baseDirectory,LinkedExecutableName)){UseShellExecute=true}:new ProcessStartInfo("explorer.exe","shell:AppsFolder\\"+registeredAppId){UseShellExecute=true};
 }
 static void LaunchLinkedApp(){Process.Start(LinkedAppStartInfo(SystemNotificationSource.RegisteredAppId(),AppDomain.CurrentDomain.BaseDirectory));}
 // Registration finishes asynchronously: a false result means "still running", so keep polling from Tick.
 void Register(){if(active||registering||disposed)return;try{registering=true;SetStatus("Chromeに連動版を登録しています…");UpdateControls();if(registrar()){registering=false;SetStatus("登録しました。連動版を開きます。");LaunchLinkedApp();UpdateControls();}else timer.Start();}catch(Exception e){registering=false;timer.Stop();SetStatus("Chrome連動版の登録に失敗しました。");Error("Chrome連動版の登録に失敗しました",e);UpdateControls();}}
 void Error(string message,Exception e){SetStatus(UiLocalization.Translate(message,CurrentLanguage)+"。"+(e is InvalidOperationException||e is InvalidDataException||e is IOException?e.Message:e is System.Runtime.InteropServices.COMException?e.Message:UiLocalization.Translate("Chrome通知連動時に問題が発生しました。",CurrentLanguage)));}
 public void Dispose(){if(disposed)return;Stop("通知の連動を終了しました。");disposed=true;IntegrationNotice=null;if(preferences.Recoverable&&ownership!=null)MessageBox.Show(UiLocalization.Translate("Chromeの通知設定を完全に元に戻すには、通知アクセスの許可を手動で解除してください。",CurrentLanguage),UiLocalization.Translate("Glass Notification",CurrentLanguage),MessageBoxButton.OK,MessageBoxImage.Information);if(ownership!=null){ownership.Dispose();ownership=null;}}
 }
}
