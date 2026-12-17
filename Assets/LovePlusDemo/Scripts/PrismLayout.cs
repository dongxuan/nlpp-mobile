using System;
using System.IO;
using System.Collections.Generic;

namespace LovePlus.Demo.Experiments
{
    // Reader for the 2D node, transform, texture-selection and visibility
    // sections of L2RG. Decode individual layouts so unsupported tracks
    // elsewhere in the resource do not invalidate the whole file.
    internal sealed class PrismLayout
    {
        internal sealed class Node
        {
            internal int Parent=-1, Texture=-1;
            internal float X,Y,Angle,Width,Height,Sx,Sy,Alpha,RepeatX=1,RepeatY=1;
            internal readonly float[] State=new float[11];
            internal void Reset()
            {
                State[0]=X; State[1]=Y; State[4]=Angle;
                State[5]=Width; State[6]=Height; State[7]=Sx; State[8]=Sy;
                State[9]=Texture; State[10]=Alpha;
            }
        }
        struct Key
        {
            internal int Time,Mode;
            internal float Value,Tangent;
        }
        sealed class Track
        {
            internal int Node,Property;
            internal Key[] Keys;
            internal float Sample(float time)
            {
                int i=0;
                while(i+1<Keys.Length && Keys[i+1].Time<=time) i++;
                var a=Keys[i];
                if(time<=a.Time || i+1==Keys.Length || a.Mode==0) return a.Value;
                var b=Keys[i+1];
                float dt=b.Time-a.Time, u=(time-a.Time)/dt;
                if(a.Mode==1) return a.Value+(b.Value-a.Value)*u;
                // Hermite tangents are measured per resource tick.
                return a.Value+(b.Value-a.Value)*u*u*(3-2*u)
                    +dt*u*(1-u)*((1-u)*a.Tangent-u*b.Tangent);
            }
        }
        internal Node[] Nodes;
        internal int[] Order,Textures;
        internal int[] Starts,Ends;
        internal bool[] Loops;
        readonly List<Track> tracks=new List<Track>();

        internal void Sample(int clip,float elapsed)
        {
            int length=Ends[clip]-Starts[clip];
            float t=Starts[clip]+(Loops[clip] && length>0 ? elapsed%length : Math.Min(length,elapsed));
            foreach(var node in Nodes) node.Reset();
            foreach(var track in tracks) Nodes[track.Node].State[track.Property]=track.Sample(t);
        }

        static int Read(BinaryReader r,int max=4096)
        {
            int v=r.ReadInt32();
            if(v<0 || v>max) throw new InvalidDataException("L2RG index "+v+" exceeds "+max);
            return v;
        }
        static float Scalar(BinaryReader r)
        {
            float v=r.ReadSingle();
            if(float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException("Invalid L2RG float");
            return v;
        }
        static void Require(bool valid)
        {
            if(!valid) throw new InvalidDataException("Unsupported L2RG layout");
        }
        int ordered;
        void Branch(BinaryReader r,int parent,int depth)
        {
            Require(depth<64);
            int id=Read(r,Nodes.Length-1);
            Require(Nodes[id].Parent==-1 && ordered<Order.Length);
            Nodes[id].Parent=parent;
            Order[ordered++]=id;
            for(int i=Read(r,Nodes.Length);i>0;i--) Branch(r,id,depth+1);
        }
        internal static PrismLayout Parse(byte[] file,int index)
        {
            using(var r=new BinaryReader(new MemoryStream(file,false)))
            {
                int textures=Read(r);
                Require(index>=0 && index<Read(r));
                r.BaseStream.Position=8+8*index;
                int offset=Read(r,file.Length), size=Read(r,file.Length-offset);
                Require(size>=24 && size<=4*1024*1024);
                r.BaseStream.Position=offset;
                using(var block=new BinaryReader(new MemoryStream(r.ReadBytes(size),false)))
                {
                    var result=new PrismLayout();
                    result.Decode(block,textures,size);
                    return result;
                }
            }
        }
        void Decode(BinaryReader r,int textureCount,int size)
        {
            Require(Read(r)==1);
            bool animated=Read(r,1)==1;
            Require(Read(r)==(animated?24:16));
            Read(r,size);
            int animation=animated?Read(r,size):size;
            if(animated) Require(Read(r,size)==size-animation);
            Require(Read(r)==1);
            Nodes=new Node[Read(r,512)];
            Order=new int[Nodes.Length];
            for(int i=0;i<Nodes.Length;i++)
            {
                Require(Read(r)==i);
                int type=Read(r,1);
                int bytes=Read(r);
                r.BaseStream.Position+=bytes;
                Read(r);Read(r);
                var n=Nodes[i]=new Node();
                n.X=Scalar(r); n.Y=Scalar(r);
                Scalar(r); Scalar(r); Scalar(r);
                n.Angle=Scalar(r);
                n.Sx=Scalar(r); n.Sy=Scalar(r);
                n.Width=Scalar(r); n.Height=Scalar(r);
                n.Alpha=1;
                if(type==1)
                {
                    Scalar(r); Scalar(r);
                    n.RepeatX=Scalar(r);
                    Scalar(r); Scalar(r);
                    n.RepeatY=Scalar(r);
                    Scalar(r); Scalar(r);
                    n.Texture=Read(r);
                }
            }
            for(int i=Read(r,Nodes.Length);i>0;i--) Branch(r,-2,0);
            Require(ordered==Nodes.Length);
            Textures=new int[Read(r,textureCount)];
            for(int i=0;i<Textures.Length;i++) Textures[i]=Read(r,textureCount-1);
            foreach(var n in Nodes) Require(n.Texture<Textures.Length);
            Require(r.BaseStream.Position==animation);
            if(!animated)
            {
                Starts=new int[1]; Ends=new int[1]; Loops=new bool[1];
                return;
            }
            int clips=Read(r,512);
            Require(clips>0);
            Starts=new int[clips]; Ends=new int[clips]; Loops=new bool[clips];
            for(int i=0;i<clips;i++)
            {
                Starts[i]=Read(r,1000000); Ends[i]=Read(r,1000000);
                Require(Ends[i]>=Starts[i]);
                Loops[i]=Read(r,1)!=0;
            }
            for(int g=Read(r,32);g>0;g--)
            {
                int type=Read(r,4);
                Require(type==0 || type==2 || type==3 || type==4);
                Read(r,1000000); Read(r,1000000);
                for(int n=Read(r,Nodes.Length);n>0;n--)
                {
                    int id=Read(r,Nodes.Length-1);
                    for(int j=Read(r,16);j>0;j--)
                    {
                        int property=Read(r,8);
                        int[] lookup=null;
                        if(type==2)
                        {
                            lookup=new int[Read(r)];
                            for(int i=0;i<lookup.Length;i++) lookup[i]=Read(r,Textures.Length-1);
                        }
                        var track=new Track { Node=id,Property=type==0?property:type==2?9:10,Keys=new Key[Read(r,65536)] };
                        Require(track.Keys.Length>0);
                        for(int i=0;i<track.Keys.Length;i++)
                        {
                            int time=r.ReadInt32(); Require(time>=-1000000 && time<=1000000);
                            Require(i==0 || time>=track.Keys[i-1].Time);
                            float value=type==3 ? Read(r,255)/255f :
                                lookup==null ? Scalar(r) : lookup[Read(r,lookup.Length-1)];
                            float tangent=Scalar(r);
                            int mode=Read(r,3);
                            track.Keys[i]=new Key {Time=time,Value=value,Tangent=tangent,Mode=lookup==null?mode:0};
                        }
                        tracks.Add(track);
                    }
                }
            }
            Require(r.BaseStream.Position==size);
        }
    }
}
