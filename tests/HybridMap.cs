// Passive Windows x64 diagnostics. No controller, device driver or affinity API.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
namespace Aibook.Diagnostics {
    public sealed class Processor {
        public int Group, Logical, Core, Efficiency, LastCacheIndex, Rank, MinRank, MaxRank;
        public int Observations, ParkedCount, ActiveCount, ActiveMaxRank;
        public bool Parked, Allocated;
        public bool? L3Mapped;
    }
    public static class HybridMap {
        [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
        static extern bool GetSystemCpuSetInformation([Out] byte[] data,int length,out int used,IntPtr process,int flags);
        [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
        static extern bool GetLogicalProcessorInformationEx(int relation,[Out] byte[] data,ref int size);
        static byte[] Read(bool caches) {
            int n=0;
            if(caches)GetLogicalProcessorInformationEx(2,null,ref n);
            else GetSystemCpuSetInformation(null,0,out n,IntPtr.Zero,0);
            for(int i=0;i<3&&n>=8&&n<=16777216;i++){
                var bytes=new byte[n];
                bool ok=caches?GetLogicalProcessorInformationEx(2,bytes,ref n):
                    GetSystemCpuSetInformation(bytes,bytes.Length,out n,IntPtr.Zero,0);
                if(ok && n>=8 && n<=bytes.Length){Array.Resize(ref bytes,n);return bytes;}
                if(Marshal.GetLastWin32Error()!=122)break;
            }
            return null;
        }
        static int Size(byte[] bytes,int pos,int field){
            if(bytes.Length-pos<8)throw new FormatException("Short record");
            int n=BitConverter.ToInt32(bytes,pos+field);
            if(n<8||n>bytes.Length-pos)throw new FormatException("Invalid record length");
            return n;
        }
        static Dictionary<int,ulong> Cache(byte[] bytes){
            var result=new Dictionary<int,ulong>();
            if(bytes==null)return result;
            for(int pos=0,len;pos<bytes.Length;pos+=len){
                len=Size(bytes,pos,4);
                if(BitConverter.ToInt32(bytes,pos)!=2)continue;
                if(len<56)return new Dictionary<int,ulong>();
                if(bytes[pos+8]!=3)continue;
                int groups=Math.Max(1,(int)BitConverter.ToUInt16(bytes,pos+38));
                if(groups>(len-40)/16)return new Dictionary<int,ulong>();
                for(int j=0;j<groups;j++){
                    int start=pos+40+j*16,group=BitConverter.ToUInt16(bytes,start+8);
                    ulong prior;result.TryGetValue(group,out prior);
                    result[group]=prior|BitConverter.ToUInt64(bytes,start);
                }
            }
            return result;
        }
        public static Processor[] Decode(byte[] sets,byte[] caches){
            if(sets==null || sets.Length==0)throw new FormatException("CPU Sets unavailable");
            var byLP=new SortedDictionary<int,Processor>();
            var l3=Cache(caches);
            for(int pos=0,len;pos<sets.Length;pos+=len){
                len=Size(sets,pos,0);
                if(BitConverter.ToInt32(sets,pos+4)!=0)continue;
                if(len<24)throw new FormatException("Short CPU Set");
                int g=BitConverter.ToUInt16(sets,pos+12),lp=sets[pos+14],flags=sets[pos+19];
                if(lp>=64||byLP.ContainsKey(g*64+lp))throw new FormatException("Processor identity");
                var p=new Processor {Group=g,Logical=lp,Core=sets[pos+15],LastCacheIndex=sets[pos+16],
                    Efficiency=sets[pos+18],Rank=sets[pos+20],Parked=(flags&1)!=0,Allocated=(flags&2)!=0};
                ulong mask;
                if(l3.TryGetValue(g,out mask)&&mask!=0)p.L3Mapped=((mask>>lp)&1)!=0;
                p.MinRank=p.MaxRank=p.Rank;p.Observations=1;p.ParkedCount=p.Parked?1:0;
                p.ActiveCount=1-p.ParkedCount;p.ActiveMaxRank=p.Parked?-1:p.Rank;
                byLP.Add(g*64+lp,p);
            }
            if(byLP.Count==0)throw new FormatException("No CPU Set");
            var result=new Processor[byLP.Count];byLP.Values.CopyTo(result,0);return result;
        }
        public static Processor[] Sample(int count,int intervalMs){
            if(IntPtr.Size!=8||Environment.OSVersion.Platform!=PlatformID.Win32NT)
                throw new PlatformNotSupportedException("64-bit Windows required");
            if(count<1||count>120||intervalMs<50||intervalMs>2000)throw new ArgumentOutOfRangeException();
            var caches=Read(true);
            var all=Decode(Read(false),caches);
            for(int i=1;i<count;i++){
                System.Threading.Thread.Sleep(intervalMs);
                var now=Decode(Read(false),caches);
                if(now.Length!=all.Length)throw new InvalidOperationException("Topology changed");
                for(int j=0;j<all.Length;j++){
                    Processor a=all[j],b=now[j];
                    if(a.Group!=b.Group||a.Logical!=b.Logical||a.Core!=b.Core||a.Efficiency!=b.Efficiency||a.LastCacheIndex!=b.LastCacheIndex)
                        throw new InvalidOperationException("Topology changed");
                    a.MinRank=Math.Min(a.MinRank,b.Rank);a.MaxRank=Math.Max(a.MaxRank,b.Rank);
                    a.ActiveMaxRank=Math.Max(a.ActiveMaxRank,b.ActiveMaxRank);
                    a.Rank=b.Rank;a.Parked=b.Parked;a.ParkedCount+=b.ParkedCount;a.ActiveCount+=b.ActiveCount;
                    a.Observations++;a.Allocated|=b.Allocated;
                }
            }
            return all;
        }
    }
}
