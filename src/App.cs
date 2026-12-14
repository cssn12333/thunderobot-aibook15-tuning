using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Threading;
using System.Collections.Generic;

internal static class Install {
    public static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AibookTuner3");
    static string PathOf(string name){return Path.Combine(Folder,name);}
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Item="AibookTuner3";
    public static Guid Id,Old;
    public static bool Host;
    public static void Log(string s){
        try {
            string f=PathOf("events.log");
            if(File.Exists(f)&&new FileInfo(f).Length>262144){File.Copy(f,f+".old",true);File.Delete(f);}
            File.AppendAllText(f,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+s+Environment.NewLine);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static void Save(string name,string text){
        string p=PathOf(name);File.WriteAllText(p+".tmp",text);
        if(File.Exists(p))File.Replace(p+".tmp",p,null);else File.Move(p+".tmp",p);
    }
    public static void SaveMode(){Save("preference.txt",Host?"host":"daily");}
    public static bool Load(){
        Directory.CreateDirectory(Folder);
        Host=File.Exists(PathOf("preference.txt"))&&File.ReadAllText(PathOf("preference.txt")).Trim()=="host";
        if(!File.Exists(PathOf("plans.txt")))return false;
        string[] a=File.ReadAllLines(PathOf("plans.txt"));Id=Guid.Parse(a[0]);Old=Guid.Parse(a[1]);
        if(Id==Guid.Empty||Old==Id||Id==Plan.Balanced)throw new Exception("方案记录无效，已停止写入");
        return true;
    }
    public static void Create(){
        Old=Plan.Current(); Id=Plan.Clone();
        try{Save("plans.txt",Id+"\r\n"+Old);}
        catch{Plan.Delete(Id);throw;}
    }
    public static void Startup(bool yes){
        using(var reg=Registry.CurrentUser.CreateSubKey(RunKey)){
            if(yes)reg.SetValue(Item,"\""+Application.ExecutablePath+"\" login");
            else reg.DeleteValue(Item,false);
        }
    }
    public static void RemoveDriverTask(){
        const string task="AibookTuner4-BOE-Start";
        string tool=Path.Combine(Environment.SystemDirectory,"schtasks.exe");
        try{
            var query=new ProcessStartInfo(tool,"/Query /TN "+task){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var p=Process.Start(query)){p.StandardOutput.ReadToEnd();p.StandardError.ReadToEnd();p.WaitForExit();if(p.ExitCode!=0)return;}
            var remove=new ProcessStartInfo(tool,"/Delete /TN "+task+" /F"){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
            using(var p=Process.Start(remove)){
                p.WaitForExit();if(p.ExitCode!=0)throw new Exception("任务删除失败");
            }
            Log("已取消原厂驱动登录任务");
        }catch(Exception ex){
            Log("保留原厂驱动登录任务 "+ex.Message);
            MessageBox.Show("驱动登录任务仍在，请在任务计划程序删除 "+task+"。","雷神调度");
        }
    }
    public static void Undo(bool removeTask=true){
        if(Load()){
            if(Plan.Current()==Id){
                try{Plan.Activate(Old);}catch{Plan.Activate(Plan.Balanced);}
            }
            if(Plan.Owned(Id))Plan.Delete(Id);
            File.Delete(PathOf("plans.txt"));
        }
        Startup(false); File.Delete(PathOf("preference.txt"));if(removeTask)RemoveDriverTask();Log("还原完成，已取消登录启动。");
    }
}
internal static class Entry {
    public const string Prefix=@"Local\AibookTune3.";
    public static readonly string[] Commands={"host","daily","status","restore","start"};
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [STAThread] static int Main(string[] args){
        SetProcessDpiAwarenessContext((IntPtr)(-4));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string cmd=args.Length>0?args[0]:"status";
        if(cmd!="login" && Array.IndexOf(Commands,cmd)<0)return 2;
        try{
            bool created;
            using(var mutex=new Mutex(true,Prefix+"main",out created)){
                if(!created){
                    if(cmd=="login")return 0;
                    for(int k=0;k<30;k++){
                        try{using(var e=EventWaitHandle.OpenExisting(Prefix+cmd)){e.Set();return 0;}}
                        catch(WaitHandleCannotBeOpenedException){Thread.Sleep(100);}
                    }
                    throw new Exception("已有调度进程尚未就绪，请查看 events.log");
                }
                if(cmd=="restore"){Thermal.Recover();Install.Undo();return 0;}
                bool exists=Install.Load();
                if(cmd=="status"&&(!exists||Plan.Current()!=Install.Id)){
                    MessageBox.Show("调度未运行。双击「一键启动调度」即可启用。","雷神 aibook 15");return 0;
                }
                if(cmd=="login"&&(!exists||Plan.Current()!=Install.Id))return 0;
                string model=Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS","SystemProductName",""));
                string processor=Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString",""));
                if(model.Trim().ToLowerInvariant()!="aibook 15"||!processor.Contains("155H")) throw new Exception("此预设仅供 aibook 15 / 155H 使用。");
                if(exists && !Plan.Owned(Install.Id))throw new Exception("未找到上次的专属方案。请先运行一键恢复原厂，再启动。");
                if(!exists)Install.Create();
                try{
                    using(var ui=new PanelWindow()){
                        ui.Start(cmd);Application.Run();
                    }
                }catch{
                    if(!exists)Install.Undo(false);
                    throw;
                }
            }
            return 0;
        }catch(Exception ex){
            Install.Log(ex.ToString());
            if(cmd!="login")MessageBox.Show(ex.Message,"雷神调度未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
    }
}
internal sealed partial class PanelWindow:Form {
    NotifyIcon tray=new NotifyIcon();
    System.Windows.Forms.Timer poll=new System.Windows.Forms.Timer();
    List<EventWaitHandle> events=new List<EventWaitHandle>();
    List<RegisteredWaitHandle> waits=new List<RegisteredWaitHandle>();
    Policy policy; readonly Thermal thermal=new Thermal();
    Sample sensor=new Sample();
    int failures;
    bool closed;
    bool Battery {get{return SystemInformation.PowerStatus.PowerLineStatus!=PowerLineStatus.Online;}}
    string Mode {get{return policy.DC?"离电续航":policy.Host?"主机性能":"日用静音";}}
    void Dispatch(string cmd) {
        if(closed)return;
        try{
            if(cmd=="restore"){poll.Stop();thermal.Stop(); Install.Undo();Exit();return;}
            if(cmd=="status"){Reveal();return;} if(cmd=="start")thermal.Retry();
            if(cmd=="daily"||cmd=="host")Install.Host=cmd=="host";
            Apply(true);
            Install.SaveMode(); Install.Startup(true);
        }catch(Exception e){Install.Log(e.ToString());MessageBox.Show(e.Message,"调度切换失败");}
    }
    void Apply(bool all){
        var p=new Policy(Install.Host,Battery);
        if(all)Plan.Configure(Install.Id,Install.Host);
        Plan.Limits(Install.Id,new Policy(Install.Host,false));
        Plan.Limits(Install.Id,new Policy(false,true));
        Plan.Activate(Install.Id);
        policy=p; thermal.Start(p);
        sensor.Tick();
        poll.Interval=policy.DC?4000:1000;
        Install.Log(Mode+"  "+Plan.Summary(Install.Id,policy.DC));
        RefreshView();
    }
    public void Start(string cmd){
        IntPtr handle=Handle;
        AppDomain.CurrentDomain.ProcessExit+=delegate{thermal.Stop();};
        AppDomain.CurrentDomain.UnhandledException+=delegate{thermal.Stop();};
        Application.ApplicationExit+=delegate{thermal.Stop();};
        foreach(string name in Entry.Commands){
            var ev=new EventWaitHandle(false,EventResetMode.AutoReset,Entry.Prefix+name);
            events.Add(ev);
            string local=name;
            waits.Add(ThreadPool.RegisterWaitForSingleObject(ev,delegate(object state,bool timeout){
                if(!closed && IsHandleCreated)try{BeginInvoke((Action)delegate{Dispatch(local);});}catch(InvalidOperationException){}
            },null,Timeout.Infinite,false));
        }
        if(cmd=="host"||cmd=="daily")Install.Host=cmd=="host";
        Apply(true);Install.SaveMode();
        if(cmd!="login")Install.Startup(true);
        poll.Tick+=delegate{Tick(false);};poll.Start();
        tray.Visible=true;
        if(cmd=="status")Reveal();
    }
    protected override void WndProc(ref Message m){
        base.WndProc(ref m);
        if(m.Msg==0x16 && m.WParam!=IntPtr.Zero){poll.Stop();thermal.Stop();}
        if(m.Msg==0x218 && policy!=null && !closed){ // PBT_APMPOWERSTATUSCHANGE / automatic resume
            int code=m.WParam.ToInt32();
            if(code==4)thermal.Stop(); if(code==18)thermal.Retry(); if((code==10 && Battery!=policy.DC) || code==18)BeginInvoke((Action)delegate{Tick(code==18);});
        }
    }
    void Tick(bool resumed){
        if(closed)return;
        try{
            if(Plan.Current()!=Install.Id){Install.Log("检测到外部切换，停止调度。");Exit();return;}
            if(resumed||policy.DC!=Battery||failures>0){
                bool change=resumed||policy.DC!=Battery;
                thermal.Retry();Apply(failures>0);
                if(change)thermal.CheckAfterTransition();
                failures=0;return;
            }
            bool valid=sensor.Tick();
            if(valid)thermal.Tick(policy,sensor.Watts,sensor.Busy,Math.Max(1,(int)Math.Round(sensor.Seconds)));
            if(valid && policy.UpdateLive(thermal.Active,thermal.Temp,sensor.Watts,sensor.Busy,sensor.Seconds)){
                Plan.Limits(Install.Id,policy);
                if(Plan.Current()!=Install.Id){Exit();return;}
                Plan.Activate(Install.Id);
                Install.Log(String.Format("{0}  {1}  {2:F1} W  CPU {3:F0}%  {4}",Mode,policy.Wide?"并行":policy.Hot?"热点":"响应",sensor.Watts,sensor.Busy,policy.Limit));
            }
            poll.Interval=policy.DC?(Visible||policy.Index>0||thermal.Temp>78?3000:8000):(policy.Host||thermal.Temp>84?1000:2000);
            RefreshView();failures=0;
        }catch(Exception e){
            Install.Log(e.Message);poll.Interval=5000;
            if(++failures>=3){
                try{if(Plan.Current()==Install.Id)Plan.Activate(Plan.Balanced);}catch(Exception ex){Install.Log(ex.Message);}
                Exit();
            }
        }
    }
    void Exit(){
        if(closed)return;closed=true;poll.Stop();thermal.Stop();tray.Visible=false;
        foreach(var w in waits)w.Unregister(null);
        foreach(var e in events)e.Dispose();
        sensor.Dispose();tray.Dispose();poll.Dispose();Application.ExitThread();
    }
}
