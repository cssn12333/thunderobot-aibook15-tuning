using System;
using System.Globalization;

// The 22 logical processors are grouped for this machine only. These readings
// are the OS's per-LP Actual Frequency counters, not requested multipliers.
public sealed class ClassFrequency : IDisposable {
    public const string Header=",pMHz,eMHz,lpMHz,pValid,eValid,lpValid";
    readonly LPFrequency[] lp=new LPFrequency[22];
    public ClassFrequency(){
        for(int i=0;i<lp.Length;i++)lp[i]=new LPFrequency(i);
    }
    public void Begin(){foreach(var meter in lp)meter.Begin();}
    public string End(){
        double[] total=new double[3];
        int[] count=new int[3];
        for(int i=0;i<lp.Length;i++){
            double f=lp[i].ReadMHz();
            if(!(f>0 && f<6000))continue;
            int type=i>=20?2:i>=2&&i<=9?1:0;
            total[type]+=f;
            count[type]++;
        }
        for(int i=0;i<3;i++)total[i]=count[i]==0?-1:total[i]/count[i];
        return string.Format(CultureInfo.InvariantCulture,",{0:F1},{1:F1},{2:F1},{3},{4},{5}",
            total[0],total[1],total[2],count[0],count[1],count[2]);
    }
    public void Dispose(){foreach(var meter in lp)meter.Dispose();}
}
