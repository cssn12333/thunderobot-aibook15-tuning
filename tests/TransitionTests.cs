using System;
using System.Threading;

// This executable links neither the hardware adapter nor WinForms.
// The mock tables are identifiers, never sent to the physical EC.
namespace System.Windows.Forms {
    enum PowerLineStatus { Online, Offline }
    static class SystemInformation {
        public static class PowerStatus { public static PowerLineStatus PowerLineStatus; }
    }
}
static class Install { public static void Log(string s){} }
static class Device {
    public static byte[] Factory=Table(20),Day=Table(21),Desk=Table(22),DC=Table(23),Quiet=Table(24),Other=Table(25);
    static byte[] Table(byte id){
        var b=new byte[130];
        for(int i=0;i<10;i++){b[i*13]=(byte)i;b[i*13+1]=id;}
        return b;
    }
    public static int mode;
    public static bool force,locked;
    static byte[] current=Factory;
    static int[] limits=new[]{32768+360,32768+480};
    public static void Verify(){}
    public static int Mode(){return mode;}
    public static bool MaxFan(){return force;}
    public static int Temp(int i){return i==0?64:37;}
    public static int Fan(int i){return 2000;}
    public static int[] Limits(){if(locked)throw new Exception("locked");return limits;}
    public static void SetLimits(int a,int b){limits=new[]{32768+a*8,32768+b*8};}
    public static void Restore(int[] old){limits=old;}
    public static bool Same(byte[] a,byte[] b){return a==b;}
    public static byte[] ReadTable(){return current;}
    public static void SetTable(byte[] t){current=t;}
    public static bool CheckRow(byte[] t,int i){return Same(t,current);}
    public static bool Is(byte[] t,int a,int b){return Same(t,current)&&limits[0]==32768+a*8&&limits[1]==32768+b*8;}
}
class TransitionTests {
    static void Check(bool yes,string title){
        if(!yes)throw new Exception("FAILED "+title);
        Console.WriteLine("PASS "+title);
    }
    static void Battery(bool on){
        System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus=on?
          System.Windows.Forms.PowerLineStatus.Offline:System.Windows.Forms.PowerLineStatus.Online;
    }
    static void Main(){
        var ac=new Policy(false,false);var dc=new Policy(true,true);var host=new Policy(true,false);
        var t=new Thermal();
        t.Start(host);Check(Device.Is(Device.Desk,56,66),"cold host");
        Battery(true);t.Start(dc);t.CheckAfterTransition();
        Check(Device.Is(Device.DC,18,28),"unplug before OEM reload");
        Device.mode=3;Device.SetTable(Device.Quiet);Device.SetLimits(20,45);
        Thread.Sleep(3300);t.Tick(dc,14,20,4);
        Check(t.Active && Device.Is(Device.DC,18,28),"delayed quiet curve");
        t.Stop();Check(Device.Is(Device.Quiet,20,45),"restore OEM quiet on sleep");
        t.Start(dc);Check(Device.Is(Device.DC,18,28),"resume on battery");
        Battery(false);t.Retry();t.Start(ac);t.CheckAfterTransition();
        Device.mode=0;Device.SetTable(Device.Factory);Device.SetLimits(45,60);
        Thread.Sleep(3300);t.Tick(ac,23,20,4);
        Check(t.Active && Device.Is(Device.Day,33,46),"replug before balance arrives");
        t.Stop();Check(Device.Is(Device.Factory,45,60),"original AC power and fan");
        t.Start(ac);Device.SetTable(Device.Other);Device.SetLimits(29,42);t.Tick(ac,33,30,11);
        Check(!t.Active && Device.Is(Device.Other,29,42),"external tool wins");
        Device.SetTable(Device.Factory);Device.SetLimits(45,60);t.Retry();t.Start(ac);
        Device.force=true;t.Tick(ac,33,10,1);
        Check(!t.Active && Device.Is(Device.Factory,45,60),"OEM max fan priority");
        Device.force=false;t.Retry();t.Start(host);Device.locked=true;t.Stop();Device.locked=false;
        Check(!t.Active && Device.Same(Device.ReadTable(),Device.Factory),"fan restored even if PL locked");
        Device.SetLimits(45,60);t.Retry();t.Start(ac);Battery(true);Device.SetLimits(16,19);t.Start(dc);
        Check(t.Active && Device.Is(Device.DC,16,19),"retain tighter battery limits");
        t.Stop();Check(Device.Is(Device.Factory,16,19),"restore tighter battery limits");
        Device.SetLimits(13,17);t.Start(dc);
        Check(!t.Active && Device.Is(Device.Factory,13,17),"very low factory power is untouched");
    }
}
