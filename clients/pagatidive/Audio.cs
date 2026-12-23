using System;
using System.Threading;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PagatiDive {
// This device uses the default multimedia endpoint. All audio stays in memory.
// Native packet ownership ends only after the driver releases the header.
sealed class AudioPort : IDisposable {
    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct Format { public ushort encoding,channels; public uint rate,bps; public ushort align,bits,extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Header { public IntPtr data;public uint length,recorded;public IntPtr user;public uint flags,loops;public IntPtr next,reserved; }
    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h,uint id,ref Format f,IntPtr cb,IntPtr arg,uint options);
    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h,uint id,ref Format f,IntPtr cb,IntPtr arg,uint options);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h,IntPtr b,int n);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h,IntPtr b,int n);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h,IntPtr b,int n);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h,IntPtr b,int n);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h,IntPtr b,int n);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h,IntPtr b,int n);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
    const int MMSYSERR_INVALHANDLE=5;
    const int WAVERR_STILLPLAYING=33;
    const int InputBuffers=8;
    readonly Queue<IntPtr> pending=new Queue<IntPtr>();
    readonly object sync=new object();
    static readonly int size=Marshal.SizeOf(typeof(Header));
    readonly bool input;
    readonly int maxBuffered;
    internal readonly uint SampleRate;
    IntPtr device;
    int buffered;
    internal AudioPort(bool record,uint sampleRate=0){
        input=record;
        uint hz=sampleRate>=8000&&sampleRate<=48000?sampleRate:(input?16000u:24000u);
        SampleRate=hz;
        maxBuffered=(int)Math.Min(960000,Math.Max(96000,hz*2*10));
        var f=new Format{encoding=1,channels=1,rate=hz,bps=hz*2,align=2,bits=16};
        var z=IntPtr.Zero;
        int err=input?waveInOpen(out device,uint.MaxValue,ref f,z,z,0):waveOutOpen(out device,uint.MaxValue,ref f,z,z,0);
        if(err!=0)throw new InvalidOperationException(record?"Microphone unavailable. Check Windows privacy settings or start Live with the mic off.":"Audio output unavailable. Turn off spoken replies and use captions.");
        try{
            if(input){
                for(int i=0;i<InputBuffers;i++)Enqueue(null);
                Check(waveInStart(device));
            }
        }catch{Dispose();throw;}
    }
    ~AudioPort(){Dispose(false);}
    static void Check(int result){if(result!=0)throw new InvalidOperationException("Audio device stopped. Check your sound devices and try again.");}
    void Enqueue(byte[] data){
        if(device==IntPtr.Zero)throw new InvalidOperationException("Audio device is closed.");
        int n=input?Math.Max(640,(int)(SampleRate/10)):data.Length;
        IntPtr dataPtr=Marshal.AllocHGlobal(n);
        IntPtr p=IntPtr.Zero;
        bool prepared=false;
        try{
            p=Marshal.AllocHGlobal(size);
            var header=new Header{length=(uint)n,data=dataPtr};
            if(data!=null)Marshal.Copy(data,0,dataPtr,n);
            Marshal.StructureToPtr(header,p,false);
            int r=input?waveInPrepareHeader(device,p,size):waveOutPrepareHeader(device,p,size);
            if(r!=0)Check(r);
            prepared=true;
            int added=input?waveInAddBuffer(device,p,size):waveOutWrite(device,p,size);
            if(added!=0){
                if(input)waveInUnprepareHeader(device,p,size);else waveOutUnprepareHeader(device,p,size);
                prepared=false;
                Check(added);
            }
            pending.Enqueue(p);
            buffered+=n;
        }catch{
            if(!prepared){
                if(p!=IntPtr.Zero)Marshal.FreeHGlobal(p);
                if(dataPtr!=IntPtr.Zero)Marshal.FreeHGlobal(dataPtr);
            }
            throw;
        }
    }
    bool Take(bool flush,out byte[] samples){
        samples=null;
        if(device==IntPtr.Zero||pending.Count==0)return false;
        if(!flush){
            var p=pending.Peek();
            var h=(Header)Marshal.PtrToStructure(p,typeof(Header));
            if((h.flags&1)==0)return false;
            int r=input?waveInUnprepareHeader(device,p,size):waveOutUnprepareHeader(device,p,size);
            if(r!=0)return false;
            pending.Dequeue();
            buffered=Math.Max(0,buffered-(int)h.length);
            if(input){
                int count=(int)Math.Min(h.recorded,h.length);
                samples=new byte[count];
                if(count>0)Marshal.Copy(h.data,samples,0,count);
            }
            Marshal.FreeHGlobal(h.data);
            Marshal.FreeHGlobal(p);
            return true;
        }
        // Flush drains every released header even if the head header is momentarily busy.
        bool freedAny=false;
        var remaining=new List<IntPtr>();
        while(pending.Count>0){
            var p=pending.Dequeue();
            var h=(Header)Marshal.PtrToStructure(p,typeof(Header));
            int r=input?waveInUnprepareHeader(device,p,size):waveOutUnprepareHeader(device,p,size);
            if(r==0){
                buffered=Math.Max(0,buffered-(int)h.length);
                Marshal.FreeHGlobal(h.data);
                Marshal.FreeHGlobal(p);
                freedAny=true;
            }else{
                remaining.Add(p);
            }
        }
        for(int i=0;i<remaining.Count;i++)pending.Enqueue(remaining[i]);
        return freedAny;
    }
    internal byte[] Read(){
        lock(sync){
            if(device==IntPtr.Zero)return null;
            byte[] data;
            if(!Take(false,out data))return null;
            while(input&&pending.Count<InputBuffers&&device!=IntPtr.Zero){
                try{Enqueue(null);}
                catch{if(pending.Count==0)throw;break;}
            }
            return data;
        }
    }
    internal static float Strength(byte[] bytes){
        if(bytes==null||bytes.Length<2)return 0;
        double peak=0;
        for(int i=0;i+1<bytes.Length;i+=2)peak=Math.Max(peak,Math.Abs((int)BitConverter.ToInt16(bytes,i)));
        return (float)Math.Min(1,peak/12000);
    }
    internal bool Playing {
        get{
            lock(sync){
                if(device==IntPtr.Zero)return false;
                byte[] unused;
                while(Take(false,out unused)){}
                return pending.Count!=0;
            }
        }
    }
    internal bool Play(byte[] pcm){
        lock(sync){
            if(device==IntPtr.Zero||pcm==null||pcm.Length==0||pcm.Length%2!=0||pcm.Length>maxBuffered)return true;
            byte[] unused;
            while(Take(false,out unused)){}
            bool reset=false;
            if(buffered+pcm.Length>maxBuffered){ResetCore(true);reset=true;}
            Enqueue(pcm);
            return !reset;
        }
    }
    void ResetCore(bool allowSleep){
        if(device==IntPtr.Zero)return;
        if(input)waveInReset(device);else waveOutReset(device);
        byte[] unused;
        int retries=allowSleep?20:3;
        for(int i=0;i<retries&&pending.Count>0;i++){
            Take(true,out unused);
            if(pending.Count>0&&allowSleep)Thread.Sleep(5);
        }
    }
    internal void Reset(){
        lock(sync)ResetCore(true);
    }
    void Dispose(bool disposing){
        lock(sync){
            if(device==IntPtr.Zero)return;
            ResetCore(disposing);
            int closeRes=input?waveInClose(device):waveOutClose(device);
            for(int i=0;i<3&&closeRes==WAVERR_STILLPLAYING&&disposing;i++){
                Thread.Sleep(10);
                ResetCore(true);
                closeRes=input?waveInClose(device):waveOutClose(device);
            }
            if(closeRes==0||closeRes==MMSYSERR_INVALHANDLE){
                device=IntPtr.Zero;
            }
        }
    }
    public void Dispose(){
        Dispose(true);
        if(device==IntPtr.Zero)GC.SuppressFinalize(this);
    }
}
}
