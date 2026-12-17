using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;

namespace RoadHeat
{
    public sealed class Visit
    {
        public int id;
        public readonly List<Observation> points=new List<Observation>();
        public int First {get {return points[0].frame;}}
        public int Last {get {return points[points.Count-1].frame;}}
        public int IndexAt(int frame)
        {
            int low=0, high=points.Count-1;
            while(low<=high)
            {
                int mid=(low+high)/2, current=points[mid].frame;
                if(current==frame)return mid;
                if(current<frame)low=mid+1; else high=mid-1;
            }
            return -1;
        }
    }

    // Per-pixel visitation by different IDs. Each ID contributes the maximum of
    // its local kernels, never the number of frames it stood in the same spot.
    public sealed class Field
    {
        public readonly int width,height;
        public readonly float[] density;
        public float peak;
        public int offImage;
        readonly int radius;
        readonly bool[] mask;
        readonly float[] temp, kernel;
        readonly List<int> touched=new List<int>();
        readonly int[] cache;
        int serial=0;
        public Field(int w,int h,XY[] polygon)
        {
            width=w; height=h;
            radius=Math.Max(4,(int)Math.Round(Math.Min(w,h)*0.024));
            int length=w*h;
            density=new float[length]; temp=new float[length];
            mask=new bool[length]; cache=new int[length];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                mask[y*w+x]=Road.Contains(polygon,new XY((x+.5f)/w,(y+.5f)/h));
            kernel=new float[radius*radius+1];
            for(int i=0;i<kernel.Length;i++)kernel[i]=(float)Math.Exp(-3.9*i/(radius*radius));
        }
        void Stamp(int x,int y)
        {
            if(x<0 || x>=width || y<0 || y>=height)return;
            int center=y*width+x;
            if(cache[center]==serial)return;
            cache[center]=serial;
            for(int yy=Math.Max(0,y-radius);yy<=Math.Min(y+radius,height-1);yy++)
                for(int xx=Math.Max(0,x-radius);xx<=Math.Min(x+radius,width-1);xx++)
                {
                    int i=yy*width+xx;
                    if(!mask[i])continue;
                    int d=(xx-x)*(xx-x)+(yy-y)*(yy-y);
                    if(d>=kernel.Length || temp[i]>=kernel[d])continue;
                    if(temp[i]==0)touched.Add(i);
                    temp[i]=kernel[d];
                }
        }
        public void Add(Visit path,Warp transform)
        {
            serial++;
            int last=-2, px=0, py=0;
            foreach(var obs in path.points)
            {
                XY p=transform==null ? obs.foot : transform.Apply(obs.foot);
                if(!p.OnImage) {offImage++;last=-2;continue;}
                int x=Math.Min(width-1,(int)(p.x*width)), y=Math.Min(height-1,(int)(p.y*height));
                int gap=Math.Max(Math.Abs(px-x),Math.Abs(py-y));
                if(last+1==obs.frame && gap<=Math.Max(width,height)*.04)
                    for(int n=1;n<gap;n++)Stamp(px+(x-px)*n/gap,py+(y-py)*n/gap);
                Stamp(x,y);
                last=obs.frame; px=x; py=y;
            }
            foreach(int i in touched) {density[i]+=temp[i];peak=Math.Max(peak,density[i]);temp[i]=0;}
            touched.Clear();
        }
    }
    public sealed class Study
    {
        public readonly List<Visit> paths=new List<Visit>();
        public readonly List<int> riderCandidates=new List<int>();
        public int roadSamples, filtered;
        public Field camera, map;
        public XY[] projectedRoad;
        public Warp transform;
        public static Study Build(Dataset data, XY[] polygon, Warp warp, float srcAspect, float mapAspect,
                                  bool skipRiders, HashSet<int> exclude, HashSet<int> include)
        {
            Road.Validate(polygon);
            var s=new Study {transform=warp};
            s.camera=NewField(srcAspect,polygon);
            if(warp!=null)
            {
                s.projectedRoad=warp.ProjectPolygon(polygon);
                s.map=NewField(mapAspect,s.projectedRoad);
            }
            foreach(var track in data.tracks.Values)
            {
                var accepted=new Visit {id=track.id};
                foreach(var obs in track.rows)
                    if(Road.Contains(polygon,obs.foot))accepted.points.Add(obs);
                if(accepted.points.Count==0)continue;
                if(track.SuspectedRider)s.riderCandidates.Add(track.id);
                if(exclude.Contains(track.id) || (skipRiders && track.SuspectedRider && !include.Contains(track.id)))
                {s.filtered++;continue;}
                s.roadSamples+=accepted.points.Count;
                s.paths.Add(accepted);
                s.camera.Add(accepted,null);
                if(s.map!=null)s.map.Add(accepted,warp);
            }
            s.paths.Sort((a,b)=>a.First==b.First ? a.id.CompareTo(b.id) : a.First.CompareTo(b.First));
            s.riderCandidates.Sort();
            return s;
        }
        static Field NewField(float aspect,XY[] p)
        {
            return aspect>=1 ? new Field(800,Math.Max(1,(int)Math.Round(800/aspect)),p)
                             : new Field(Math.Max(1,(int)Math.Round(800*aspect)),800,p);
        }
        public int Until(int frame)
        {
            int i=0;
            while(i<paths.Count && paths[i].First<=frame)i++;
            return i;
        }
        public void Save(string directory, Run run, int mapW,int mapH, bool satellite)
        {
            var inv=CultureInfo.InvariantCulture;
            using(var log=new StreamWriter(Path.Combine(directory,"road_ids.csv")))
            using(var output=new StreamWriter(Path.Combine(directory,"road_points.csv")))
            {
                log.WriteLine("id,first_source_frame,last_source_frame,first_seconds,last_seconds,observations_on_road");
                output.WriteLine("id,source_frame,seconds,foot_x_px,foot_y_px,confidence,"+
                    (satellite ? "map_x_px,map_y_px" : "scheme_x_px,scheme_y_px")+",in_view");
                foreach(var path in paths)
                {
                    log.WriteLine(string.Format(inv,"{0},{1},{2},{3:F3},{4:F3},{5}",path.id,path.First,path.Last,
                        path.First/(double)run.fps,path.Last/(double)run.fps,path.points.Count));
                    foreach(var obs in path.points)
                    {
                        var p=transform==null ? new XY(-1,-1) : transform.Apply(obs.foot);
                        output.WriteLine(string.Format(inv,"{0},{1},{2:F3},{3:F2},{4:F2},{5:F3},{6},{7},{8}",
                            path.id,obs.frame,obs.frame/(double)run.fps,obs.foot.x*run.width,obs.foot.y*run.height,obs.score,
                            p.OnImage?(p.x*mapW).ToString("F2",inv):"",p.OnImage?(p.y*mapH).ToString("F2",inv):"",p.OnImage?1:0));
                    }
                }
            }
            File.WriteAllText(Path.Combine(directory,"review_riders.txt"),string.Join(", ",riderCandidates));
        }
    }

    // Demonstration only. The ground paths deliberately include an initial inside
    // observation, a repeated entrance, a sidewalk-only track and a likely cyclist.
    public static class Example
    {
        public static Dataset Create(out Run run, out XY[] road)
        {
            run=new Run {startFrame=0,frames=500,fps=25,width=1280,height=720,cameraKey="demo",
                source="synthetic",status="completed",schema=1,riderCheck=true};
            road=new[]{new XY(.36f,.2f),new XY(.64f,.2f),new XY(.96f,.95f),new XY(.04f,.95f)};
            var d=new Dataset();
            for(int frame=0;frame<500;frame++)
            {
                float u=frame/499f;
                for(int i=0;i<10;i++)
                {
                    float f=(frame-i*24)/220f;
                    if(f<0 || f>1)continue;
                    float x=.08f+.84f*f;
                    float y=(i<7?.48f:.72f)+.014f*(i%4)+.04f*(float)Math.Sin(f*4+i*.24f);
                    d.Add(new Observation(frame,10+i,new XY(i%2==0?x:1-x,y),.9f,-1));
                }
                d.Add(new Observation(frame,20,new XY(.065f,.22f+.4f*u),.91f,-1));
                d.Add(new Observation(frame,21,new XY(.5f+.41f*(float)Math.Sin(u*7.4),.36f),.96f,-1));
                d.Add(new Observation(frame,22,new XY(.52f,.24f+u*.69f),.82f,frame%5==0?1:-1));
            }
            return d;
        }
        public static Warp Scheme()
        {
            return Warp.Fit(new[]{new XY(.36f,.2f),new XY(.64f,.2f),new XY(.96f,.95f),new XY(.04f,.95f)},
                new[]{new XY(.92f,.27f),new XY(.92f,.73f),new XY(.08f,.73f),new XY(.08f,.27f)},1280,720);
        }
    }
}
