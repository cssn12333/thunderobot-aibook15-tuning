using System;
using System.Runtime.InteropServices;
public sealed class LPFrequency : IDisposable {
 [DllImport("pdh.dll")] static extern uint PdhOpenQueryW(IntPtr path, IntPtr u, out IntPtr q);
 [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr q, string path, IntPtr u, out IntPtr c);
 [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
 [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr c,uint flags,IntPtr t,out Val v);
 [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);
 [StructLayout(LayoutKind.Explicit)] struct Val{[FieldOffset(0)] public uint status;[FieldOffset(8)] public double x;}
 IntPtr q,c;
 public LPFrequency(int lp){
 if(PdhOpenQueryW(IntPtr.Zero,IntPtr.Zero,out q)!=0)return; if(PdhAddEnglishCounterW(q,@"\Processor Information(0,"+lp+@")\Actual Frequency",IntPtr.Zero,out c)!=0)c=IntPtr.Zero;
 }
 public void Begin(){if(c!=IntPtr.Zero)PdhCollectQueryData(q);}
 public double ReadMHz(){Val v;if(c==IntPtr.Zero||PdhCollectQueryData(q)!=0||PdhGetFormattedCounterValue(c,0x200|0x8000,IntPtr.Zero,out v)!=0||v.status>1)return -1;return (int)Math.Round(v.x);}
 public void Dispose(){if(q!=IntPtr.Zero)PdhCloseQuery(q);q=c=IntPtr.Zero;}
}
