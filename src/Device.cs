using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;

// This adapter only supports the verified R07BB09 aibook 15-MTL. No firmware writes.
// The EC tables and package limits are volatile. Never take ownership of an unknown curve.
internal static class Device {
    const string Dll=@"C:\Program Files\Thunderobot\Thunderobot_Control_Centre\BOEKernelDriver\hwinterface.dll";
    const string ExpectedDll="5893B40EE9BACEEBB462A94F8A498C3D458E407F5F91607016BB7CCA204D7DC8";
    const ulong Ec=0xFE0B0200, Control=0xFE0B0400, Table=0xFE0B0800, Power=0xFEDC5900;
    [DllImport(Dll,EntryPoint="GetHwPhysicalAddressByOffset",CallingConvention=CallingConvention.Cdecl)]
    static extern int ReadByteAt(ulong addr,ulong zero,byte offset);
    [DllImport(Dll,EntryPoint="SetHwPhysicalAddressByOffset",CallingConvention=CallingConvention.Cdecl)]
    static extern byte WriteByteAt(byte value,ulong addr,ulong zero,byte offset);
    static bool Verified;
    public static void Verify(){
        if(Verified)return;
        const string path=@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS";
        if(Convert.ToString(Registry.GetValue(path,"SystemSKU","")).Trim()!="aibook 15-MTL" ||
           Convert.ToString(Registry.GetValue(path,"BIOSVersion","")).Trim()!="R07BB09")
            throw new Exception("机型或 BIOS 不符");
        using(var sha=SHA256.Create())using(var f=File.OpenRead(Dll)){
            if(BitConverter.ToString(sha.ComputeHash(f)).Replace("-","")!=ExpectedDll)throw new Exception("驱动库版本不同");
        }
        Verified=true;
    }
    public sealed class DriverUnavailable : IOException {
        public DriverUnavailable():base("BOE 驱动未就绪"){}
    }
    static int R(ulong addr,int off){
        int x=ReadByteAt(addr,0,(byte)off);if(x<0||x>255)throw new DriverUnavailable();
        return x;
    }
    static void W(ulong addr,int off,int x){
        if(!Verified || x<0 || x>255 || !((addr==Table&&off>=0&&off<130)||(addr==Power&&(off==160||off==161||off==164||off==165))))throw new InvalidOperationException();
        if(WriteByteAt((byte)x,addr,0,(byte)off)==0)throw new IOException("硬件写入失败");
    }
    public static int Mode(){return R(Control,248);}
    public static bool MaxFan(){return R(Control,90)!=0;}
    public static int Temp(int i){return R(Ec,i);}
    public static int Fan(int which){
        int off=which==1?152:248;
        int hi=R(Ec,off),lo=R(Ec,off+1);
        if(hi!=R(Ec,off))return R(Ec,off)*256+R(Ec,off+1);
        return hi*256+lo;
    }
    public static byte[] ReadTable(){
        byte[] b=new byte[130];for(int i=0;i<b.Length;i++)b[i]=(byte)R(Table,i);return b;
    }
    public static bool Same(byte[] a,byte[] b){
        if(a==null||b==null||a.Length!=b.Length)return false;
        for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
        return true;
    }
    public static void SetTable(byte[] bytes){
        if(bytes.Length!=130)throw new Exception("曲线长度不符");
        byte[] original=ReadTable();
        if(Same(original,bytes))return;
        try {
            for(int i=129;i>=0;i--)if(original[i]!=bytes[i])W(Table,i,bytes[i]);
            if(!Same(ReadTable(),bytes))throw new Exception("风扇表回读失败");
        }catch{
            for(int i=129;i>=0;i--)if(original[i]!=bytes[i])W(Table,i,original[i]);
            throw;
        }
    }
    public static bool CheckRow(byte[] b,int row){
        for(int i=row*13;i<(row+1)*13;i++)if(R(Table,i)!=b[i])return false;return true;
    }
    static int Word(int off){return R(Power,off)+256*R(Power,off+1);}
    // On this BIOS a resume can restore only the factory PL1 while the low
    // DC PL2 remains in place. Accept exactly the observed register image.
    // Require two matching reads and a matching untouched factory curve on AC.
    public static bool FactoryTiming(){return Word(162)==0x00DD && Word(166)==0x0042;}
    public static bool IsSplitResume(){
        return Word(160)==0x8168 && Word(164)==0x80E0 && FactoryTiming();
    }
    public static bool RepairFactoryAC(Func<bool> onAC){
        if(!Verified || !onAC() || !IsSplitResume())return false;
        for(int n=0;n<2;n++){
            if(n==1)Thread.Sleep(180);
            if(!onAC() || Mode()!=0 || MaxFan() || !Same(ReadTable(),Factory))return false;
            int temp=Temp(0),c=Temp(1),wifi=Temp(2),body=Temp(3);
            if(temp<10 || temp>=83 || c<5 || c>=68 || wifi<5 || wifi>=57 || body<5 || body>=48 ||
               Fan(1)<1200 || Fan(2)<1200 || !IsSplitResume() || !onAC())return false;
        }
        // The differing byte alone changes PL2 from 28 W back to factory 60 W.
        W(Power,165,0x81);
        if(Word(160)!=0x8168 || Word(162)!=0x00DD || Word(164)!=0x81E0 || Word(166)!=0x0042)
            throw new IOException("唤醒功耗恢复回读异常");
        return true;
    }
    public static bool RepairBattery(Func<bool> onDC,byte[] expected){
        if(!Verified || !(Same(expected,Factory)||Same(expected,DC)) || !onDC() || !IsSplitResume())return false;
        for(int n=0;n<2;n++){
            if(n==1)Thread.Sleep(180);
            if(Mode()!=0 || MaxFan() || !Same(ReadTable(),expected) || !IsSplitResume() || !onDC())return false;
        }
        // Lower PL1 only. Never raise a limit on a DC repair.
        SetWord(160,0x8168,0x8090);
        if(Word(160)!=0x8090 || Word(162)!=0x00DD || Word(164)!=0x80E0 || Word(166)!=0x0042)
            throw new IOException("离电功耗恢复回读异常");
        return true;
    }
    public static int[] Limits(){
        if((R(Power,167)&128)!=0)throw new Exception("功耗墙已锁");
        int x=Word(160),y=Word(164);
        if(x<32768+8*8||y<x||y>32768+115*8)throw new Exception("功耗墙状态异常");
        return new int[]{x,y};
    }
    static void SetWord(int off,int from,int to){
        if(from==to)return;
        if(to<32768+8*8||to>32768+115*8)throw new Exception("超出允许范围");
        // When crossing a byte boundary avoid an intermediate higher setting.
        if((to>>8)<(from>>8))W(Power,off+1,to>>8);
        W(Power,off,to&255);
        if((to>>8)>(from>>8))W(Power,off+1,to>>8);
    }
    static void Pair(int[] before,int x,int y){
        if(x>before[1])SetWord(164,before[1],y);
        SetWord(160,before[0],x);
        if(x<=before[1])SetWord(164,before[1],y);
    }
    public static void Restore(int[] original){
        int[] cur=Limits();Pair(cur,original[0],original[1]);
        int[] rb=Limits();if(rb[0]!=original[0]||rb[1]!=original[1])throw new Exception("恢复功耗回读错误");
    }
    public static void SetLimits(int x,int y){
        if(x<15||x>70||y<x||y>80)throw new ArgumentOutOfRangeException("PL");
        int[] prev=Limits();
        try{Restore(new int[]{32768+8*x,32768+8*y});}
        catch{Restore(prev);throw;}
    }
    public static readonly byte[] Factory=Convert.FromBase64String("AAAAAAAARgAoACgAMgEUEgEDQUskLSMsLTwCFxUBA0ZQKDIoMDdNAxoYAQNJUy03KzdITwQdGgEDTFUyOjI8SlEFIB4BA1BYNz43QUxTBiQhAQNSWjpCPEZOVQcoJAEDVV89R0FLUFcIKCQBA1hsQlpGUFJaCSgkAQNkeEt4S3hUeA==");
    public static readonly byte[] Day=Curve(
        new int[]{18,18,20,23,26,29,32,38,46,53},new int[]{57,66,73,79,84,88,91,94,97,120},
        new int[]{39,42,46,50,54,58,62,66,70,120});
    // The same floor as the 44 W qualification runs. Only the speed bytes
    // in rows 0..6 differ. Keep all EC timing, hysteresis and hot rows.
    public static readonly byte[] DayLoad=DailyParallelAir();
    static byte[] DailyParallelAir(){
        byte[] b=(byte[])Day.Clone();
        for(int i=0;i<7;i++)b[i*13+1]=b[i*13+2]=35;
        return b;
    }
    public static readonly byte[] Desk54=Curve(
        new int[]{18,21,25,29,33,37,41,45,47,53},new int[]{62,69,75,79,82,85,89,93,99,120},
        new int[]{40,44,48,52,56,60,64,68,72,120},true);
    // Exact v5.4 tables are recognized only for recovery. Do not accept
    // partial matches from an unknown OEM curve.
    public static readonly byte[] DeskLoad54=HighAir(Desk54);
    public static readonly byte[] Desk=HostCurve();
    static byte[] HostCurve(){
        byte[] b=(byte[])Desk54.Clone();
        // The EC can promote at equality. The v5.4 value 99 gives >98 C.
        b[9*13+5]=93;
        return b;
    }
    // Let the existing level 4 targets act as a floor while the case cools.
    // Preserve all timing bytes, temperature thresholds and higher fan targets.
    public static readonly byte[] DeskWarm=WarmAir();
    static byte[] WarmAir(){
        byte[] b=(byte[])Desk.Clone();
        for(int j=0;j<4*13;j+=13){b[j+1]=Desk[4*13+1];b[j+2]=Desk[4*13+2];}
        return b;
    }
    // A short host-only lead at the start of heavy work. Preserve every
    // temperature and timing byte. The EC retains autonomous speed control.
    public static readonly byte[] DeskLoad=HighAir(Desk);
    static byte[] HighAir(byte[] source){
        byte[] b=(byte[])source.Clone();
        for(int i=2;i<8;i++){
            int rpm=i==2?40:i==3?43:i<6?45:47;
            b[i*13+1]=(byte)(rpm+1);
            b[i*13+2]=(byte)rpm;
        }
        return b;
    }
    // At high temperature the EC may still be walking through the lower
    // rows. Give every row the same highest verified target during this hold.
    public static readonly byte[] DeskHot=HotAir();
    static byte[] HotAir(){
        byte[] b=(byte[])DeskLoad.Clone();
        for(int j=0;j<130;j+=13)b[j+1]=b[j+2]=53;
        return b;
    }
    // Parallel work can heat up faster than the EC walks the middle rows.
    // Keep the 99 C top step. Do not touch the OEM full-fan switch.
    public static readonly byte[] DeskCompute=ComputeAir();
    static byte[] ComputeAir(){
        byte[] b=(byte[])DeskLoad.Clone();
        for(int j=0;j<9*13;j+=13){b[j+1]=48;b[j+2]=47;}
        return b;
    }
    public static bool HostTable(byte[] b){
        return Same(b,Desk)||Same(b,DeskWarm)||Same(b,DeskLoad)||Same(b,DeskHot)||Same(b,DeskCompute)||Same(b,Desk54)||Same(b,DeskLoad54);
    }
    public static readonly byte[] DC=Curve(
        new int[]{0,18,18,20,23,26,31,38,46,53},new int[]{54,65,72,78,83,87,91,94,97,120},
        new int[]{35,39,44,48,52,57,62,66,70,120});
    static byte[] Curve(int[] fan,int[] cpu,int[] body,bool desk=false){
        int[][] sensors={cpu,new int[]{44,49,54,59,63,67,71,75,79,120},new int[]{40,44,48,52,56,60,64,68,72,120},body};
        byte[] b=new byte[130];
        for(int i=0;i<10;i++){
            int j=i*13;
            b[j]=(byte)i;b[j+1]=(byte)(fan[i]==0?0:Math.Min(53,fan[i]+(desk && i>=7?1:2)));b[j+2]=(byte)fan[i];
            // Measured on R07BB09: the old 1/5 pair took ~6 s to raise
            // the target and ~2 s to lower it. Use the short count on both
            // sides for host only. Temperature hysteresis prevents chatter.
            b[j+3]=(byte)(i==0?0:1);b[j+4]=(byte)(i==0?0:desk?1:i<=6?5:3);
            for(int s=0;s<4;s++){
                int gap=s==0?(i>=8?3:6):5;
                if(desk && s==0 && i>=4 && i<=7)gap=8;
                if(desk && s==0 && i==8)gap=4;
                b[j+5+s*2]=(byte)(i==0?0:sensors[s][i-1]-gap);
                b[j+6+s*2]=(byte)sensors[s][i];
            }
        }
        return b;
    }
}
