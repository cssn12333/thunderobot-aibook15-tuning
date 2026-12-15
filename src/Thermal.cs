using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using System.Security.Cryptography;

// Single owner. All operations run on the control thread except emergency process teardown.
internal sealed class Thermal {
    public bool Active{get;private set;}
    public bool Assisting{get{return Active && curve!=null && curve.Assisting;}}
    public int Temp,Case,Wifi,Body,F1,F2,A,B;
    public string Reason="等待驱动";
    int originalMode,lastChange,row,attempt,tries;
    byte[] baseline,applied;
    int[] stock;
    Heat curve;
    bool dc,disabled,driverPending;
    // A power transition can be followed by a delayed firmware reload. Check once,
    // only after a supply change/resume, and only accept a matching factory state.
    Stopwatch transition;
    public void CheckAfterTransition(){transition=Stopwatch.StartNew();}
    void Recheck(Policy p){
        transition=null;
        if(p.DC!=OnBattery() || disabled)return;
        if(!Active){Start(p);return;}
        int mode=Device.Mode();
        if(Device.MaxFan() || (mode!=0 && !(mode==3 && p.DC)))return;
        var table=Device.ReadTable();
        var cur=Device.Limits();
        bool same=Device.Same(table,applied);
        if(mode==originalMode && same && cur[0]==32768+A*8 && cur[1]==32768+B*8)return;
        bool balance=mode==0 && (Device.Same(table,Device.Factory)||same)
            && cur[0]==32768+360 && cur[1]==32768+480;
        bool quiet=p.DC && mode==3 && !Known(table) && GoodTable(table)
            && cur[0]>=32768+15*8 && cur[0]<=32768+25*8;
        if(balance||quiet){Install.Log("供电切换后检测到原厂重载");Start(p);}
    }
    static bool OnBattery(){return SystemInformation.PowerStatus.PowerLineStatus!=PowerLineStatus.Online;}
    static bool Known(byte[] b){return Device.Same(b,Device.Day)||Device.Same(b,Device.Desk)||Device.Same(b,Device.DC);}
    static bool GoodTable(byte[] table){
        for(int i=0;i<10;i++){
            int j=i*13;
            if(table[j]!=i || table[j+1]>56||table[j+2]>56||table[j+3]>10||table[j+4]>20)return false;
            for(int s=5;s<13;s+=2)if(table[j+s]>table[j+s+1]||table[j+s+1]>125)return false;
        }
        return true;
    }
    void Sense(){
        Temp=Device.Temp(0);Case=Device.Temp(1);Wifi=Device.Temp(2);Body=Device.Temp(3);
        F1=Device.Fan(1);F2=Device.Fan(2);
        if(Temp<10||Temp>110||Case<5||Case>105||Body<5||Body>90||Wifi<5||Wifi>100||F1>6500||F2>6500)
            throw new Exception("传感器读数异常");
    }
    const int ParallelPeak=24;
    int Target1 {get{return dc?Math.Min(curve.PL1,(stock[0]-32768)/8):curve.PL1;}}
    int Target2(bool wide){
        if(!dc)return curve.PL2;
        int allowed=Math.Min(curve.PL2,(stock[1]-32768)/8);
        return wide?Math.Min(ParallelPeak,allowed):allowed;
    }
    void SetBudget(bool wide=false){
        int x=Target1,y=Target2(wide);
        if(x==A&&y==B)return;
        if(dc!=OnBattery())throw new Exception("电源正在切换");
        Device.SetLimits(x,y);A=x;B=y;
        Install.Log(String.Format("PL {0}/{1} W  CPU {2} C  CPUS {3} C  RPM {4}/{5}",A,B,Temp,Case,F1,F2));
    }
    public static void Recover(){
        try{
            Device.Verify();
            if(Device.Mode()!=0||!Known(Device.ReadTable()))return;
            if(!OnBattery())Device.SetLimits(45,60);
            Device.SetTable(Device.Factory);
        }catch(Exception ex){Install.Log("未接管 "+ex.Message);}
    }
    public void Retry(){disabled=false;attempt=tries=0;}
    // Never start a vendor application or repeatedly restart a stopped service.
    // If the OEM driver returns, only resume our exact values or an OEM baseline.
    void DriverReturned(Policy p){
        try{
            Device.Verify();
            int mode=Device.Mode();
            byte[] table=Device.ReadTable();
            int[] pl=Device.Limits();
            if(p.DC!=OnBattery())return;
            bool own=applied!=null && curve!=null && baseline!=null && stock!=null &&
                mode==originalMode && Device.Same(table,applied) &&
                pl[0]==32768+A*8 && pl[1]==32768+B*8;
            bool factory=mode==0 && Device.Same(table,Device.Factory) &&
                pl[0]==32768+360 && pl[1]==32768+480;
            bool quiet=p.DC && mode==3 && !Known(table) && GoodTable(table) &&
                pl[0]>=32768+15*8 && pl[0]<=32768+25*8;
            driverPending=false;
            if(Device.MaxFan() || !(own || factory || quiet)){
                disabled=true;Reason="外部控制已接管";Install.Log(Reason);return;
            }
            if(own)Active=true;
            attempt=tries=0;Install.Log("原厂驱动已恢复，重新校验调度");
            Start(p);
        }catch(Device.DriverUnavailable){driverPending=true;tries=Math.Min(3,tries+1);}
        catch(Exception ex){driverPending=false;Fail(ex);}
    }
    public void Start(Policy p) {
        lock(this){
            if(disabled)return;
            if(driverPending){DriverReturned(p);return;}
            try{
                dc=p.DC;
                Device.Verify();Sense();
                int mode=Device.Mode();
                if(Device.MaxFan()||(!dc && mode!=0)||(dc && mode!=0 && mode!=3))throw new Exception("原厂模式优先");
                var current=Device.ReadTable();
                int[] cur=Device.Limits();
                if(!Active || originalMode!=mode || !Known(current)){
                    if(mode==0 && Known(current)){
                        // Recover the exact Balance state captured on this verified machine after a crash.
                        baseline=Device.Factory;
                        stock=new int[]{32768+45*8,32768+60*8};
                    }else{
                        if((mode==0&&!Device.Same(current,Device.Factory)) || !GoodTable(current)||Known(current))
                            throw new Exception("检测到其他曲线");
                        if(cur[0]<32768+15*8||cur[1]>32768+90*8)throw new Exception("原厂功耗状态未知");
                        baseline=current;stock=cur;
                    }
                    originalMode=mode;
                }
                if(!dc && (stock[0]!=32768+360||stock[1]!=32768+480)){
                    if(mode==0 && (Device.Same(current,Device.Factory)||Known(current)) && cur[0]==32768+360 && cur[1]==32768+480)stock=cur;
                    else throw new Exception("等待原厂均衡功耗");
                }
                bool own=Active && cur[0]==32768+A*8 && cur[1]==32768+B*8;
                if(dc && !own && (cur[0]<stock[0] || cur[1]<stock[1]))stock=cur;
                if(dc && stock[0]<32768+15*8)throw new Exception("原厂离电限制优先");
                if(dc!=OnBattery())return;
                curve=new Heat(p.Host,dc);
                curve.Update(Temp,Case,Wifi,Body,F1,F2,0,0,0);
                byte[] next=dc?Device.DC:p.Host?Device.Desk:Device.Day;
                Active=true; A=B=0;row=0;
                if(!p.Host)SetBudget();
                Device.SetTable(next);applied=next;
                SetBudget();Reason="";tries=attempt=lastChange=0;
                Install.Log("EC 130 字节回读通过  "+(dc?"DC":p.Host?"主机":"日用"));
            }catch(Exception ex){Fail(ex);}
        }
    }
    void Fail(Exception e){
        Reason=e.Message;
        Install.Log("硬件暂停  "+Reason);
        Stop();
        if(e is Device.DriverUnavailable){
            driverPending=true;Reason="等待 BOE 驱动恢复";attempt=tries=0;transition=null;return;
        }
        if(++tries>=3)disabled=true;
    }
    public void Tick(Policy p,double watts,double busy,double dt,bool interacting=false){
        int step=Math.Max(1,(int)Math.Round(dt));
        lock(this){
            if(disabled)return;
            if(driverPending){
                attempt+=step;
                if(attempt>=(tries>=2?60:15)){attempt=0;DriverReturned(p);}
                return;
            }
            if(transition!=null && transition.ElapsedMilliseconds>=3200){
                try{Recheck(p);}catch(Exception ex){Fail(ex);}
                if(!Active)return;
            }
            if(!Active){attempt+=step;if(attempt>=15){attempt=0;Start(p);}return;}
            try{
                if(dc!=OnBattery())return;
                Sense();
                if(Device.Mode()!=originalMode||Device.MaxFan()){
                    if(transition!=null && !Device.MaxFan())return;
                    Stop(); Reason="原厂模式接管";disabled=true;return;
                }
                lastChange+=step;
                curve.Update(Temp,Case,Wifi,Body,F1,F2,watts,busy,step,interacting);
                bool wide=p.NextWide(busy,dt);
                if(lastChange>=10 || Target1!=A || Target2(wide)!=B){
                    lastChange=0;
                    var cur=Device.Limits();
                    if(!Device.CheckRow(applied,row) || cur[0]!=32768+A*8||cur[1]!=32768+B*8){
                        if(transition!=null)return;
                        Stop(); Reason="外部控制已接管"; disabled=true; return;
                    }
                    row=(row+3)%10;
                }
                SetBudget(wide);
            }catch(Exception ex){Fail(ex);}
        }
    }
    public void Stop(){
        lock(this){
            if(!Active)return;
            try{
                if(Device.Mode()==originalMode){
                    bool ownsPower=false,ownsFan=false,raise=false;
                    bool canRaise=!OnBattery()||stock[0]<=32768+25*8;
                    try{
                        int[] cur=Device.Limits();
                        ownsPower=cur[0]==32768+A*8 && cur[1]==32768+B*8;
                        raise=stock[0]>cur[0]||stock[1]>cur[1];
                        if(ownsPower && canRaise && !raise)Device.Restore(stock);
                    }finally{
                        ownsFan=Device.Mode()==originalMode && Known(Device.ReadTable());
                        if(ownsFan)Device.SetTable(baseline);
                    }
                    if(ownsPower && canRaise && raise && Device.Mode()==originalMode)Device.Restore(stock);
                    Install.Log("退出硬件调度，曲线归还="+ownsFan+"，原功耗 "+(ownsPower&&canRaise?"已恢复":"由系统管理"));
                }else Install.Log("原厂模式已改变，未覆盖新模式");
            }catch(Exception ex){
                Install.Log("还原异常  "+ex.Message);
                Reason="请检查原厂温控";
            }
            Active=false;
        }
    }
    public string Detail(){
        return Active?String.Format("{0} °C    双风扇 {1} / {2} RPM    功耗墙 {3} / {4} W",Temp,F1,F2,A,B):"系统调度   ·   "+Reason;
    }
}
