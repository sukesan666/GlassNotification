using System;
using System.IO;
namespace Glass {
// Size-capped diagnostic log for integration stop/restart events, so a
// long-running session that stops receiving notifications leaves evidence.
// Writes are rare (lifecycle events only) and must never throw into callers.
public static class DiagnosticLog {
 static readonly object gate=new object();
 const long MaxBytes=256*1024;
 internal static string OverridePath;
 static string LogPath {get{string custom=OverridePath;return !string.IsNullOrEmpty(custom)?custom:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassNotification.OSLink","diagnostic.log");}}
 public static void Write(string message){
  try{
   lock(gate){
    string path=LogPath;
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    var info=new FileInfo(path);
    if(info.Exists&&info.Length>MaxBytes){
     string[] lines=File.ReadAllLines(path);
     int keep=Math.Min(lines.Length,500);
     var kept=new string[keep];
     Array.Copy(lines,lines.Length-keep,kept,0,keep);
     File.WriteAllLines(path,kept);
    }
    File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff",System.Globalization.CultureInfo.InvariantCulture)+" "+message+Environment.NewLine);
   }
  }catch{}
 }
}
}
