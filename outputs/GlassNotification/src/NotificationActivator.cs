using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
namespace Glass {
public interface INotificationActivator {
 bool Activate(SystemNotification notification);
}
public sealed class ChromeNotificationActivator : INotificationActivator {
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
 struct NOTIFICATION_USER_INPUT_DATA {
  [MarshalAs(UnmanagedType.LPWStr)] public string Key;
  [MarshalAs(UnmanagedType.LPWStr)] public string Value;
 }
 [ComImport,Guid("53E31837-6600-4A81-9395-75CFFE746F94"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface INotificationActivationCallback {
  void Activate(
   [In,MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
   [In,MarshalAs(UnmanagedType.LPWStr)] string invokedArgs,
   [In,MarshalAs(UnmanagedType.LPArray,SizeParamIndex=3)] NOTIFICATION_USER_INPUT_DATA[] data,
   [In,MarshalAs(UnmanagedType.U4)] uint dataCount);
 }
 [ComImport,Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IApplicationActivationManager {
  int ActivateApplication(
   [In,MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
   [In,MarshalAs(UnmanagedType.LPWStr)] string arguments,
   [In] uint options,
   out uint processId);
 }
 [StructLayout(LayoutKind.Sequential,Pack=4)]
 struct PROPERTYKEY {public Guid fmtid;public uint pid;}
 [StructLayout(LayoutKind.Sequential)]
 struct PROPVARIANT {public ushort vt,r1,r2,r3;public IntPtr ptrVal;public ulong pad;}
 [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IPropertyStore {
  int GetCount(out uint cProps);
  int GetAt([In] uint iProp,out PROPERTYKEY pkey);
  int GetValue([In] ref PROPERTYKEY key,out PROPVARIANT pv);
  int SetValue([In] ref PROPERTYKEY key,[In] ref PROPVARIANT propvar);
  int Commit();
 }
 [DllImport("ole32.dll",ExactSpelling=true,PreserveSig=true)]
 static extern int CoCreateInstance([In] ref Guid rclsid,IntPtr pUnkOuter,uint dwClsContext,[In] ref Guid riid,[MarshalAs(UnmanagedType.Interface)] out INotificationActivationCallback ppv);
 [DllImport("ole32.dll",ExactSpelling=true,PreserveSig=true)]
 static extern int CoCreateInstance([In] ref Guid rclsid,IntPtr pUnkOuter,uint dwClsContext,[In] ref Guid riid,[MarshalAs(UnmanagedType.Interface)] out IApplicationActivationManager ppv);
 [DllImport("ole32.dll",ExactSpelling=true)]
 static extern int CoInitializeEx(IntPtr reserved,uint flags);
 [DllImport("ole32.dll",ExactSpelling=true)]
 static extern void CoUninitialize();
 [DllImport("ole32.dll",ExactSpelling=true)]
 static extern int PropVariantClear(ref PROPVARIANT pvar);
 delegate bool EnumWindowsProc(IntPtr hWnd,IntPtr lParam);
 [DllImport("user32.dll")]
 static extern bool AllowSetForegroundWindow(int dwProcessId);
 [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent,IntPtr after,string className,string windowTitle);
 [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc lpEnumFunc,IntPtr lParam);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
 [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
 [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hWnd);
 [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hWnd,int nCmdShow);
 [DllImport("user32.dll",EntryPoint="SwitchToThisWindow")] static extern void SwitchToThisWindow(IntPtr hWnd,bool fAltTab);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd,out uint processId);
 [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint dwDesiredAccess,bool bInheritHandle,uint dwProcessId);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool QueryFullProcessImageNameW(IntPtr hProcess,uint dwFlags,StringBuilder lpExeName,ref uint lpdwSize);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int GetApplicationUserModelId(IntPtr hProcess,ref uint length,StringBuilder sb);
 [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr hObject);
 [DllImport("shell32.dll",ExactSpelling=true)] static extern int SHGetPropertyStoreForWindow(IntPtr hwnd,[In] ref Guid riid,[MarshalAs(UnmanagedType.Interface)] out IPropertyStore ppv);
 [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int SHGetPropertyStoreFromParsingName(string pszPath,IntPtr pbc,int flags,[In] ref Guid riid,[MarshalAs(UnmanagedType.Interface)] out IPropertyStore ppv);
  [DllImport("ole32.dll",ExactSpelling=true)] static extern int CoAllowSetForegroundWindow([MarshalAs(UnmanagedType.IUnknown)] object pUnk,IntPtr lpvReserved);
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd,int nIndex);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd,out RECT lpRect);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int dwAttribute,out int pvAttribute,int cbAttribute);
  [StructLayout(LayoutKind.Sequential)] struct RECT {public int Left,Top,Right,Bottom;}
 const int SW_RESTORE=9;
 const int ASFW_ANY=-1;
 const uint CLSCTX_INPROC_SERVER=1;
 const uint CLSCTX_LOCAL_SERVER=4;
 const uint PROCESS_QUERY_LIMITED_INFORMATION=0x1000;
 static readonly Guid CallbackIid=new Guid("53E31837-6600-4A81-9395-75CFFE746F94");
 static readonly Guid ApplicationActivationManagerClsid=new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C");
 static readonly Guid ApplicationActivationManagerIid=new Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D");
 static readonly Guid PropertyStoreIid=new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
 static readonly PROPERTYKEY PkeyAppUserModelId=new PROPERTYKEY {fmtid=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),pid=5};
 static readonly PROPERTYKEY PkeyToastActivatorClsid=new PROPERTYKEY {fmtid=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),pid=26};
 static readonly PROPERTYKEY PkeyLinkTargetParsingPath=new PROPERTYKEY {fmtid=new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"),pid=2};
 static readonly Guid DefaultChromeClsid=new Guid("A2C6CB58-C076-425C-ACB7-6D19D64428CD");
 static readonly Guid[] KnownChromeClsids=new[]{
  DefaultChromeClsid,
  new Guid("B9206A83-1628-40F8-9F79-99E4F572C9C2"), // Chrome Beta
  new Guid("F4534B46-86F0-459E-B198-8FF85E6E8CA4"), // Chrome Dev
  new Guid("0A0740E2-C2B7-4475-A059-F02A0B7F869A"), // Chrome Canary
  new Guid("7D4A0453-6119-48CB-B1FD-58134F4F6825")  // Chromium
 };
 sealed class StartMenuShortcutEntry {public Guid ToastActivatorClsid;public string TargetExePath;}
 static readonly object shortcutGate=new object();
 static Dictionary<string,StartMenuShortcutEntry> shortcutCache;
 static DateTime shortcutCacheExpires=DateTime.MinValue;
 static int warmupStarted;
 static string cachedChromeExe;
 static readonly ChromeActivationRoutes routes=new ChromeActivationRoutes(ReadRegisteredClsids,ScanChromeClsids,delegate{return DateTime.UtcNow;});
 readonly Func<string,string,bool> comActivator;
 readonly Func<string,string,bool> processLauncher;
 readonly Func<string> chromePathResolver;
 readonly INotificationPayloadSource payloadSource;
 public ChromeNotificationActivator():this(TryActivateCom,StartProcess,FindChromeExecutable,new WpnDatabasePayloadSource()){}
 internal ChromeNotificationActivator(Func<string,string,bool> com,Func<string,string,bool> launcher,Func<string> pathResolver):this(com,launcher,pathResolver,null){}
 internal ChromeNotificationActivator(Func<string,string,bool> com,Func<string,string,bool> launcher,Func<string> pathResolver,INotificationPayloadSource payloads){
  comActivator=com??TryActivateCom;
  processLauncher=launcher??StartProcess;
  chromePathResolver=pathResolver??FindChromeExecutable;
  payloadSource=payloads;
 }
 internal static void WarmUp(){
  if(System.Threading.Interlocked.CompareExchange(ref warmupStarted,1,0)!=0)return;
  var thread=new System.Threading.Thread(delegate(){
   int initialized=CoInitializeEx(IntPtr.Zero,0);
   try{
    FindChromeExecutable();
    EnsureShortcutCache();
   }catch{}
   finally{if(initialized>=0)CoUninitialize();}
  }){IsBackground=true,Name="GlassActivatorWarmUp"};
  thread.Start();
 }
 internal static bool IsChromeSender(string senderId){
  string id=string.IsNullOrWhiteSpace(senderId)?"Chrome":senderId.Trim();
  return id.IndexOf("Chrome",StringComparison.OrdinalIgnoreCase)>=0||id.IndexOf("Chromium",StringComparison.OrdinalIgnoreCase)>=0;
 }
 internal static string[] CandidateExecutableNames(string senderId,string appName){
  var list=new List<string>();
  Action<string> add=delegate(string value){
   if(string.IsNullOrWhiteSpace(value))return;
   string clean=value.Trim();
   if(clean.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))clean=clean.Substring(0,clean.Length-4);
   if(clean.Length>0&&!list.Exists(delegate(string s){return string.Equals(s,clean,StringComparison.OrdinalIgnoreCase);}))list.Add(clean);
  };
  add(senderId);
  if(!string.IsNullOrWhiteSpace(senderId)){
   int bang=senderId.IndexOf('!');
   string beforeBang=(bang>0?senderId.Substring(0,bang):senderId).Trim();
   if(beforeBang.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))beforeBang=beforeBang.Substring(0,beforeBang.Length-4);
   int dot=beforeBang.LastIndexOf('.');
   if(dot>=0&&dot+1<beforeBang.Length)add(beforeBang.Substring(dot+1));
  }
  add(appName);
  return list.ToArray();
 }
  public bool Activate(SystemNotification notification){
   if(notification==null)return false;
   if(string.IsNullOrWhiteSpace(notification.LaunchArguments)&&notification.Id!=0&&payloadSource!=null&&payloadSource.IsAvailable){
    try{
     string xml=payloadSource.FindPayload(notification.Id);
     if(!string.IsNullOrEmpty(xml)){
      var parsed=NotificationImageResolver.ParseLaunchInfo(xml);
      if(parsed!=null){
       if(!string.IsNullOrEmpty(parsed.Launch))notification.LaunchArguments=parsed.Launch;
       if(string.IsNullOrEmpty(notification.ActivationType)&&!string.IsNullOrEmpty(parsed.ActivationType))notification.ActivationType=parsed.ActivationType;
       if(string.IsNullOrEmpty(notification.ProtocolTargetPfn)&&!string.IsNullOrEmpty(parsed.ProtocolTargetPfn))notification.ProtocolTargetPfn=parsed.ProtocolTargetPfn;
      }
     }
    }catch{}
   }
   string senderId=string.IsNullOrWhiteSpace(notification.SenderId)?"Chrome":notification.SenderId.Trim();
   string launch=notification.LaunchArguments;
   bool explicitProtocol=string.Equals(notification.ActivationType,"protocol",StringComparison.OrdinalIgnoreCase);
   if(explicitProtocol&&!string.IsNullOrWhiteSpace(launch)&&LaunchUri(launch,true))return true;
   string targetUrl=ExtractTargetUrl(launch,notification.Body);
   bool isChrome=IsChromeSender(senderId);
   if(isChrome){
     string profileDir=ExtractProfileDirectory(launch);
     if(!string.IsNullOrWhiteSpace(launch)){
      if(comActivator==TryActivateCom)BringChromeOrPwaToFront(senderId);
      if(comActivator(senderId,launch)){if(comActivator==TryActivateCom)BringChromeOrPwaToFront(senderId);return true;}
     }
     string exe=chromePathResolver();
    if(!string.IsNullOrWhiteSpace(exe))return LaunchChrome(exe,profileDir,targetUrl);
    if(!string.IsNullOrWhiteSpace(targetUrl))return processLauncher(targetUrl,null);
    return false;
   }
   if(!string.IsNullOrWhiteSpace(launch)&&LaunchUri(launch,false))return true;
   if(TryActivateAppCom(senderId,launch)){FocusByAumidIfRunning(senderId);return true;}
   if(LaunchPackageApp(senderId,launch))return true;
   if(!string.IsNullOrWhiteSpace(targetUrl)&&processLauncher(targetUrl,null))return true;
   if(ActivateAppExecutable(senderId,notification.App))return true;
   return false;
  }
  internal static bool IsSafeProtocolScheme(string scheme,bool explicitProtocol){
   if(string.IsNullOrWhiteSpace(scheme))return false;
   string s=scheme.Trim().ToLowerInvariant();
   if(s=="file"||s=="javascript"||s=="vbscript"||s=="data"||s=="about"||s=="mk"||s=="res"||s=="ms-msdt"||s=="search-ms"||s=="search"||s=="shell")return false;
   if(!char.IsLetter(s[0]))return false;
   for(int i=1;i<s.Length;i++){
    char c=s[i];
    if(!char.IsLetterOrDigit(c)&&c!='+'&&c!='-'&&c!='.')return false;
   }
   if(explicitProtocol)return true;
   return s=="http"||s=="https"||s=="mailto"||s.StartsWith("ms-")||s=="slack"||s=="discord"||s=="zoommtg"||s=="line"||s=="steam"||s=="vscode"||s=="obsidian"||s=="spotify"||s=="msteams"||s=="tg";
  }
  static bool LaunchUri(string uriString,bool explicitProtocol){
   if(string.IsNullOrWhiteSpace(uriString))return false;
   Uri uri;
   if(Uri.TryCreate(uriString.Trim(),UriKind.Absolute,out uri)){
    if(IsSafeProtocolScheme(uri.Scheme,explicitProtocol)){
     try{
      var info=new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true};
      Process.Start(info);
      return true;
     }catch{return false;}
    }
   }
   return false;
  }
  static bool LaunchPackageApp(string appUserModelId,string launchArgs){
   if(string.IsNullOrWhiteSpace(appUserModelId))return false;
   if(appUserModelId.IndexOf('!')>0){
    if(TryActivateApplicationManager(appUserModelId,launchArgs))return true;
    try{
     var info=new ProcessStartInfo("explorer.exe","shell:AppsFolder\\"+appUserModelId){UseShellExecute=true};
     Process.Start(info);
     return true;
    }catch{return false;}
   }
   return false;
  }
  static bool TryActivateApplicationManager(string appUserModelId,string launchArgs){
   int initialized=CoInitializeEx(IntPtr.Zero,0);
   if(initialized<0&&initialized!=unchecked((int)0x80010106))return false;
   try{
    Guid clsid=ApplicationActivationManagerClsid,iid=ApplicationActivationManagerIid;
    IApplicationActivationManager manager;
    int hr=CoCreateInstance(ref clsid,IntPtr.Zero,CLSCTX_INPROC_SERVER|CLSCTX_LOCAL_SERVER,ref iid,out manager);
    if(hr>=0&&manager!=null){
     try{
      try{CoAllowSetForegroundWindow(manager,IntPtr.Zero);}catch{}
      uint pid;
      return manager.ActivateApplication(appUserModelId,launchArgs??string.Empty,0,out pid)>=0;
     }finally{
      if(Marshal.IsComObject(manager))Marshal.ReleaseComObject(manager);
     }
    }
    return false;
   }catch{return false;}
   finally{if(initialized>=0)CoUninitialize();}
  }
  static bool TryActivateAppCom(string appUserModelId,string invokedArgs){
   if(string.IsNullOrWhiteSpace(appUserModelId))return false;
   var clsids=GetAppClsids(appUserModelId);
   if(clsids.Count==0)return false;
   int initialized=CoInitializeEx(IntPtr.Zero,0);
   if(initialized<0&&initialized!=unchecked((int)0x80010106))return false;
   try{
    foreach(Guid clsid in clsids){
     try{
      Guid currentClsid=clsid,iid=CallbackIid;
      INotificationActivationCallback callback;
      int hr=CoCreateInstance(ref currentClsid,IntPtr.Zero,CLSCTX_LOCAL_SERVER,ref iid,out callback);
      if(hr>=0&&callback!=null){
       try{
        try{CoAllowSetForegroundWindow(callback,IntPtr.Zero);}catch{}
         callback.Activate(appUserModelId,invokedArgs??string.Empty,new NOTIFICATION_USER_INPUT_DATA[0],0);
        return true;
       }finally{
        if(Marshal.IsComObject(callback))Marshal.ReleaseComObject(callback);
       }
      }
     }catch{}
    }
    return false;
   }finally{if(initialized>=0)CoUninitialize();}
  }
  static List<Guid> GetAppClsids(string appUserModelId){
   var list=new List<Guid>();
   if(string.IsNullOrWhiteSpace(appUserModelId))return list;
   foreach(var root in new[]{Registry.CurrentUser,Registry.LocalMachine,Registry.ClassesRoot}){
    try{
     using(var key=root.OpenSubKey(@"Software\Classes\AppUserModelId\"+appUserModelId)){
      if(key!=null){
       Guid custom;
       if(Guid.TryParse(Convert.ToString(key.GetValue("CustomActivator")),out custom)&&!list.Contains(custom))list.Add(custom);
      }
     }
    }catch{}
    try{
     using(var key=root.OpenSubKey(@"AppUserModelId\"+appUserModelId)){
      if(key!=null){
       Guid custom;
       if(Guid.TryParse(Convert.ToString(key.GetValue("CustomActivator")),out custom)&&!list.Contains(custom))list.Add(custom);
      }
     }
    }catch{}
   }
   Guid direct;
   if(Guid.TryParse(appUserModelId,out direct)&&!list.Contains(direct))list.Add(direct);
   var shortcut=GetStartMenuShortcut(appUserModelId);
   if(shortcut!=null&&shortcut.ToastActivatorClsid!=Guid.Empty&&!list.Contains(shortcut.ToastActivatorClsid))list.Add(shortcut.ToastActivatorClsid);
   return list;
  }
  static Dictionary<string,StartMenuShortcutEntry> EnsureShortcutCache(){
   lock(shortcutGate){
    if(shortcutCache!=null&&DateTime.UtcNow<shortcutCacheExpires)return shortcutCache;
   }
   var built=ScanStartMenuShortcuts();
   lock(shortcutGate){
    shortcutCache=built;
    shortcutCacheExpires=DateTime.UtcNow.AddMinutes(10);
    return shortcutCache;
   }
  }
  static StartMenuShortcutEntry GetStartMenuShortcut(string appUserModelId){
   if(string.IsNullOrWhiteSpace(appUserModelId))return null;
   StartMenuShortcutEntry entry;
   return EnsureShortcutCache().TryGetValue(appUserModelId.Trim(),out entry)?entry:null;
  }
  static Dictionary<string,StartMenuShortcutEntry> ScanStartMenuShortcuts(){
   var map=new Dictionary<string,StartMenuShortcutEntry>(StringComparer.OrdinalIgnoreCase);
   string[] roots={
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Microsoft\Windows\Start Menu\Programs"),
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),@"Microsoft\Windows\Start Menu\Programs")
   };
   foreach(string root in roots){
    if(string.IsNullOrEmpty(root)||!Directory.Exists(root))continue;
    try{
     foreach(string lnk in Directory.GetFiles(root,"*.lnk",SearchOption.AllDirectories)){
      ReadShortcutEntry(lnk,map);
     }
    }catch{}
   }
   return map;
  }
  static void ReadShortcutEntry(string lnkPath,Dictionary<string,StartMenuShortcutEntry> map){
   IPropertyStore store=null;
   try{
    Guid iid=PropertyStoreIid;
    if(SHGetPropertyStoreFromParsingName(lnkPath,IntPtr.Zero,0,ref iid,out store)<0||store==null)return;
    string aumid=ReadPropertyString(store,PkeyAppUserModelId);
    if(string.IsNullOrWhiteSpace(aumid))return;
    aumid=aumid.Trim();
    Guid clsid=ReadPropertyGuid(store,PkeyToastActivatorClsid);
    string target=ReadPropertyString(store,PkeyLinkTargetParsingPath);
    StartMenuShortcutEntry existing;
    if(!map.TryGetValue(aumid,out existing)){
     existing=new StartMenuShortcutEntry();
     map[aumid]=existing;
    }
    if(existing.ToastActivatorClsid==Guid.Empty&&clsid!=Guid.Empty)existing.ToastActivatorClsid=clsid;
    if(string.IsNullOrEmpty(existing.TargetExePath)&&!string.IsNullOrWhiteSpace(target)&&target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))existing.TargetExePath=target.Trim();
   }catch{}
   finally{if(store!=null&&Marshal.IsComObject(store))Marshal.ReleaseComObject(store);}
  }
  static string ReadPropertyString(IPropertyStore store,PROPERTYKEY key){
   PROPVARIANT pv=new PROPVARIANT();
   try{
    if(store.GetValue(ref key,out pv)<0)return null;
    if(pv.vt==31&&pv.ptrVal!=IntPtr.Zero)return Marshal.PtrToStringUni(pv.ptrVal);
    if(pv.vt==8&&pv.ptrVal!=IntPtr.Zero)return Marshal.PtrToStringBSTR(pv.ptrVal);
    return null;
   }catch{return null;}
   finally{try{PropVariantClear(ref pv);}catch{}}
  }
  static Guid ReadPropertyGuid(IPropertyStore store,PROPERTYKEY key){
   PROPVARIANT pv=new PROPVARIANT();
   try{
    if(store.GetValue(ref key,out pv)<0)return Guid.Empty;
    if(pv.vt==72&&pv.ptrVal!=IntPtr.Zero)return (Guid)Marshal.PtrToStructure(pv.ptrVal,typeof(Guid));
    if(pv.vt==31&&pv.ptrVal!=IntPtr.Zero){
     Guid parsed;
     if(Guid.TryParse(Marshal.PtrToStringUni(pv.ptrVal),out parsed))return parsed;
    }
    return Guid.Empty;
   }catch{return Guid.Empty;}
   finally{try{PropVariantClear(ref pv);}catch{}}
  }
  static string GetWindowAppUserModelId(IntPtr hwnd){
   if(hwnd==IntPtr.Zero)return null;
   IPropertyStore store=null;
   try{
    Guid iid=PropertyStoreIid;
    if(SHGetPropertyStoreForWindow(hwnd,ref iid,out store)>=0&&store!=null){
     string prop=ReadPropertyString(store,PkeyAppUserModelId);
     if(!string.IsNullOrWhiteSpace(prop))return prop.Trim();
    }
   }catch{}
   finally{if(store!=null&&Marshal.IsComObject(store))Marshal.ReleaseComObject(store);}
   uint pid;
   GetWindowThreadProcessId(hwnd,out pid);
   if(pid==0)return null;
   IntPtr hProcess=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,false,pid);
   if(hProcess==IntPtr.Zero)return null;
   try{
    uint length=260;
    var sb=new StringBuilder((int)length);
    if(GetApplicationUserModelId(hProcess,ref length,sb)==0&&sb.Length>0)return sb.ToString();
   }catch{}
   finally{CloseHandle(hProcess);}
   return null;
  }
  static IntPtr FindWindowByAppUserModelId(string appUserModelId){
   if(string.IsNullOrWhiteSpace(appUserModelId))return IntPtr.Zero;
   string target=appUserModelId.Trim();
   IntPtr found=IntPtr.Zero;
   try{
    EnumWindows(delegate(IntPtr hwnd,IntPtr lParam){
     if(!IsMainAppWindow(hwnd))return true;
     string aumid=GetWindowAppUserModelId(hwnd);
     if(!string.IsNullOrEmpty(aumid)&&string.Equals(aumid,target,StringComparison.OrdinalIgnoreCase)){found=hwnd;return false;}
     return true;
    },IntPtr.Zero);
   }catch{}
   return found;
  }
  static void FocusByAumidIfRunning(string senderId){
   IntPtr hwnd=FindWindowByAppUserModelId(senderId);
   if(hwnd!=IntPtr.Zero)FocusWindow(hwnd);
  }
  static void BringChromeOrPwaToFront(string senderId){
   if(!string.IsNullOrWhiteSpace(senderId)&&!string.Equals(senderId,"Chrome",StringComparison.OrdinalIgnoreCase)){
    IntPtr pwa=FindWindowByAppUserModelId(senderId);
    if(pwa!=IntPtr.Zero){FocusWindow(pwa);return;}
   }
   BringChromeToFront();
  }
  static IntPtr FindVisibleWindowByNames(string[] names){
   if(names==null||names.Length==0)return IntPtr.Zero;
   IntPtr found=IntPtr.Zero;
   try{
    EnumWindows(delegate(IntPtr hwnd,IntPtr lParam){
     if(!IsMainAppWindow(hwnd))return true;
     string exe=GetProcessFileName(hwnd);
     if(string.IsNullOrEmpty(exe))return true;
     string baseName=Path.GetFileNameWithoutExtension(exe);
     for(int i=0;i<names.Length;i++){
      if(string.Equals(baseName,names[i],StringComparison.OrdinalIgnoreCase)){found=hwnd;return false;}
     }
     return true;
    },IntPtr.Zero);
   }catch{}
   return found;
  }
  static bool ActivateAppExecutable(string senderId,string appName){
   IntPtr byAumid=FindWindowByAppUserModelId(senderId);
   if(byAumid!=IntPtr.Zero){
    FocusWindow(byAumid);
    return true;
   }
   string[] names=CandidateExecutableNames(senderId,appName);
   IntPtr existing=FindVisibleWindowByNames(names);
   if(existing!=IntPtr.Zero){
    FocusWindow(existing);
    return true;
   }
   var shortcut=GetStartMenuShortcut(senderId);
   if(shortcut!=null&&!string.IsNullOrEmpty(shortcut.TargetExePath)&&File.Exists(shortcut.TargetExePath)){
    if(StartProcess(shortcut.TargetExePath,null))return true;
   }
   foreach(string clean in names){
    foreach(var root in new[]{Registry.CurrentUser,Registry.LocalMachine}){
     foreach(string sub in new[]{
      @"Software\Microsoft\Windows\CurrentVersion\App Paths\"+clean+".exe",
      @"Software\Microsoft\Windows\CurrentVersion\App Paths\"+clean
     }){
      try{
       using(var key=root.OpenSubKey(sub)){
        if(key!=null){
         string raw=Convert.ToString(key.GetValue(null));
         string exe=ExtractExePath(raw);
         if(!string.IsNullOrEmpty(exe)&&File.Exists(exe)){
          StartProcess(exe,null);
          return true;
         }
        }
       }
      }catch{}
     }
    }
   }
   return false;
  }
 bool LaunchChrome(string exe,string profileDir,string url){
  var args=new List<string>();
  if(!string.IsNullOrWhiteSpace(profileDir)&&IsSafeToken(profileDir))args.Add("--profile-directory=\""+profileDir+"\"");
  if(!string.IsNullOrWhiteSpace(url))args.Add("\""+url+"\"");
  return processLauncher(exe,string.Join(" ",args.ToArray()));
 }
 static bool IsSafeToken(string value){
  foreach(char c in value)if(c=='"'||c=='\0'||c=='\r'||c=='\n')return false;
  return true;
 }
 internal static string ExtractProfileDirectory(string launch){
  if(string.IsNullOrWhiteSpace(launch))return null;
  string[] parts=launch.Split('|');
  // Chrome toast format: index 0=type, 1=notificationType, 2=profileId, 3=appUserModelId, 4=incognito, 5=origin, 6=notificationId
  if(parts.Length>=6&&!string.IsNullOrWhiteSpace(parts[2]))return parts[2].Trim();
  return null;
 }
 internal static string ExtractTargetUrl(string launch,string body){
  if(!string.IsNullOrWhiteSpace(launch)){
   Uri direct;
   if(Uri.TryCreate(launch.Trim(),UriKind.Absolute,out direct)&&(direct.Scheme=="http"||direct.Scheme=="https"))return direct.AbsoluteUri;
   string[] parts=launch.Split('|');
   if(parts.Length>=6){
    string origin=parts[5].Trim();
    Uri uri;
    if(Uri.TryCreate(origin,UriKind.Absolute,out uri)&&(uri.Scheme=="http"||uri.Scheme=="https"))return uri.AbsoluteUri;
   }
  }
  if(!string.IsNullOrWhiteSpace(body)){
   foreach(string token in body.Split(new[]{' ','\t','\r','\n','　'},StringSplitOptions.RemoveEmptyEntries)){
    string candidate=token.Trim('\"','\'','(',')','[',']','<','>','「','」','『','』');
    Uri uri;
    if(Uri.TryCreate(candidate,UriKind.Absolute,out uri)&&(uri.Scheme=="http"||uri.Scheme=="https"))return uri.AbsoluteUri;
   }
  }
  return null;
 }
 static string GetProcessFileName(IntPtr hwnd){
  uint pid;
  GetWindowThreadProcessId(hwnd,out pid);
  if(pid==0)return null;
  IntPtr hProcess=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,false,pid);
  if(hProcess==IntPtr.Zero)return null;
  try{
   var sb=new StringBuilder(512);
   uint size=(uint)sb.Capacity;
   if(!QueryFullProcessImageNameW(hProcess,0,sb,ref size))return null;
   return Path.GetFileName(sb.ToString());
  }finally{CloseHandle(hProcess);}
 }
 static bool IsMainAppWindow(IntPtr hwnd){
   if(hwnd==IntPtr.Zero||!IsWindowVisible(hwnd)||IsHungAppWindow(hwnd))return false;
   try{
    int exStyle=GetWindowLong(hwnd,-20);
    if((exStyle&0x00000080)!=0||(exStyle&0x08000000)!=0)return false;
    int cloaked=0;
    if(DwmGetWindowAttribute(hwnd,14,out cloaked,4)==0&&cloaked!=0)return false;
    if(!IsIconic(hwnd)){
     RECT rect;
     if(GetWindowRect(hwnd,out rect)&&(rect.Right-rect.Left<120||rect.Bottom-rect.Top<80))return false;
    }
   }catch{return false;}
   return true;
  }
  static void FocusWindow(IntPtr hwnd){
   if(hwnd==IntPtr.Zero||IsHungAppWindow(hwnd))return;
   try{
    if(IsIconic(hwnd))ShowWindowAsync(hwnd,SW_RESTORE);
    if(!SetForegroundWindow(hwnd)||GetForegroundWindow()!=hwnd)SwitchToThisWindow(hwnd,true);
   }catch{}
  }
  static IntPtr FindChromeWindow(){
   try{
    IntPtr after=IntPtr.Zero;
    while(true){
     IntPtr hwnd=FindWindowExW(IntPtr.Zero,after,"Chrome_WidgetWin_1",null);
     if(hwnd==IntPtr.Zero)break;
     if(IsMainAppWindow(hwnd)){
      string exe=GetProcessFileName(hwnd);
      if(string.Equals(exe,"chrome.exe",StringComparison.OrdinalIgnoreCase))return hwnd;
     }
     after=hwnd;
    }
   }catch{}
   return IntPtr.Zero;
  }
  static void BringChromeToFront(){
   FocusWindow(FindChromeWindow());
  }
 internal static void PrepareForegroundActivation(){
  try{AllowSetForegroundWindow(ASFW_ANY);}catch{}
 }
 static bool TryActivateCom(string appUserModelId,string invokedArgs){
  // Run COM activation with balanced apartment initialization.
  int initialized=CoInitializeEx(IntPtr.Zero,0);
  if(initialized<0&&initialized!=unchecked((int)0x80010106))return false;
  try{
   foreach(Guid clsid in FindChromeClsids(appUserModelId)){
    try{
     Guid currentClsid=clsid,iid=CallbackIid;
     INotificationActivationCallback callback;
     int hr=CoCreateInstance(ref currentClsid,IntPtr.Zero,CLSCTX_LOCAL_SERVER,ref iid,out callback);
     if(hr>=0&&callback!=null){
      try{
       try{CoAllowSetForegroundWindow(callback,IntPtr.Zero);}catch{}
        callback.Activate(appUserModelId,invokedArgs,new NOTIFICATION_USER_INPUT_DATA[0],0);
       routes.Remember(appUserModelId,clsid);
       return true;
      }finally{
       if(Marshal.IsComObject(callback))Marshal.ReleaseComObject(callback);
      }
     }
    }catch{}
   }
   return false;
  }finally{if(initialized>=0)CoUninitialize();}
 }
 internal static IEnumerable<Guid> FindChromeClsids(string appUserModelId){
  return routes.Candidates(appUserModelId);
 }
 static IEnumerable<Guid> ReadRegisteredClsids(string appUserModelId){
  var list=new List<Guid>();
  if(!string.IsNullOrWhiteSpace(appUserModelId)){
   foreach(var root in new[]{Registry.CurrentUser,Registry.LocalMachine}){
    try{
     using(var key=root.OpenSubKey(@"Software\Classes\AppUserModelId\"+appUserModelId)){
      if(key!=null){
       Guid custom;
       if(Guid.TryParse(Convert.ToString(key.GetValue("CustomActivator")),out custom)&&!list.Contains(custom))list.Add(custom);
      }
     }
    }catch{}
   }
  }
  if(!list.Contains(DefaultChromeClsid))list.Add(DefaultChromeClsid);
  return list;
 }
 static IEnumerable<Guid> ScanChromeClsids(){
  // Instant resolution using known Chrome CLSIDs without multi-thousand registry scans.
  return KnownChromeClsids;
 }
 public static string FindChromeExecutable(){
  string cached=cachedChromeExe;
  if(!string.IsNullOrEmpty(cached)&&File.Exists(cached))return cached;
  foreach(var root in new[]{Registry.CurrentUser,Registry.LocalMachine}){
   foreach(string subKey in new[]{
    @"Software\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe",
    @"Software\Clients\StartMenuInternet\Google Chrome\shell\open\command"
   }){
    try{
     using(var key=root.OpenSubKey(subKey)){
      if(key==null)continue;
      string raw=Convert.ToString(key.GetValue(null));
      string cleaned=ExtractExePath(raw);
      if(!string.IsNullOrEmpty(cleaned)&&File.Exists(cleaned)){cachedChromeExe=cleaned;return cleaned;}
     }
    }catch{}
   }
  }
  string[] candidates={
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Google\Chrome\Application\chrome.exe"),
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),@"Google\Chrome\Application\chrome.exe"),
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Google\Chrome\Application\chrome.exe")
  };
  foreach(string candidate in candidates)if(!string.IsNullOrEmpty(candidate)&&File.Exists(candidate)){cachedChromeExe=candidate;return candidate;}
  return null;
 }
 internal static string ExtractExePath(string command){
  if(string.IsNullOrWhiteSpace(command))return null;
  string trimmed=command.Trim();
  if(trimmed.StartsWith("\"",StringComparison.Ordinal)){
   int end=trimmed.IndexOf('"',1);
   if(end>1)return trimmed.Substring(1,end-1);
  }
  int exeIndex=trimmed.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);
  return exeIndex>0?trimmed.Substring(0,exeIndex+4).Trim():trimmed;
 }
 static bool StartProcess(string fileName,string arguments){
  try{
   bool directExe=!string.IsNullOrWhiteSpace(fileName)&&fileName.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&File.Exists(fileName);
   var info=new ProcessStartInfo(fileName){UseShellExecute=!directExe};
   if(!string.IsNullOrWhiteSpace(arguments))info.Arguments=arguments;
   Process.Start(info);
   return true;
  }catch{return false;}
 }
}
// Cache identifiers, never COM objects: each worker owns and releases its callback.
internal sealed class ChromeActivationRoutes {
 sealed class Entry {public Guid[] Values;public DateTime Expires;}
 readonly object gate=new object();
 readonly Dictionary<string,Entry> senders=new Dictionary<string,Entry>(StringComparer.Ordinal);
 readonly Func<string,IEnumerable<Guid>> registered;readonly Func<IEnumerable<Guid>> scan;readonly Func<DateTime> now;
 Entry fallback;
 internal ChromeActivationRoutes(Func<string,IEnumerable<Guid>> registered,Func<IEnumerable<Guid>> scan,Func<DateTime> now){this.registered=registered;this.scan=scan;this.now=now;}
 internal void Remember(string sender,Guid successful){
  lock(gate){
   Entry entry;if(!senders.TryGetValue(sender??string.Empty,out entry)||now()>=entry.Expires)return;
   var values=new List<Guid> {successful};foreach(Guid id in entry.Values)if(id!=successful)values.Add(id);
   entry.Values=values.ToArray();
  }
 }
 internal IEnumerable<Guid> Candidates(string sender){
  sender=sender??string.Empty;
  Guid[] preferred;
  lock(gate){
   Entry entry;DateTime time=now();
   if(!senders.TryGetValue(sender,out entry)||time>=entry.Expires){
    if(senders.Count>=64)senders.Clear();
    entry=new Entry {Values=new List<Guid>(registered(sender)).ToArray(),Expires=time.AddMinutes(5)};senders[sender]=entry;
   }
   preferred=entry.Values;
  }
  var seen=new HashSet<Guid>();
  foreach(Guid id in preferred)if(seen.Add(id))yield return id;
  Guid[] extra;
  lock(gate){
   DateTime time=now();
   if(fallback==null||time>=fallback.Expires)fallback=new Entry {Values=new List<Guid>(scan()).ToArray(),Expires=time.AddMinutes(5)};
   extra=fallback.Values;
  }
  foreach(Guid id in extra)if(seen.Add(id))yield return id;
 }
}
}
