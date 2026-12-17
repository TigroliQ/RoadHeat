using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace RoadHeat
{
    // All coordinates are normalized, with (0,0) at top left in both images.
    [Serializable]
    public struct XY
    {
        public float x, y;
        public XY(float x, float y) { this.x = x; this.y = y; }
        public bool OnImage { get { return x >= 0 && x <= 1 && y >= 0 && y <= 1; } }
        public static double Cross(XY a, XY b, XY p)
        {
            return (double)(b.x - a.x) * (p.y - a.y) - (double)(b.y - a.y) * (p.x - a.x);
        }
    }

    public static class Road
    {
        public static XY Pixel(float x, float y) { return new XY(x / 1920f, y / 1080f); }
        public static XY[] ApproxC0027()
        {
            return new[] { Pixel(0,544), Pixel(460,448), Pixel(950,356), Pixel(1260,300),
                Pixel(1590,300), Pixel(1428,450), Pixel(1256,600), Pixel(1009,800),
                Pixel(685,1080), Pixel(0,1080) };
        }
        public static bool Contains(XY[] polygon, XY p)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Length-1; i < polygon.Length; j=i++)
            {
                XY a = polygon[j], b = polygon[i];
                if (Math.Abs(XY.Cross(a,b,p)) < 1e-8 &&
                    p.x >= Math.Min(a.x,b.x)-1e-6 && p.x <= Math.Max(a.x,b.x)+1e-6 &&
                    p.y >= Math.Min(a.y,b.y)-1e-6 && p.y <= Math.Max(a.y,b.y)+1e-6) return true;
                if ((a.y > p.y) != (b.y > p.y) && p.x < a.x + (b.x-a.x)*(p.y-a.y)/(b.y-a.y))
                    inside = !inside;
            }
            return inside;
        }
        static bool Touch(XY a, XY b, XY c, XY d)
        {
            if (Math.Max(a.x,b.x)<Math.Min(c.x,d.x) || Math.Min(a.x,b.x)>Math.Max(c.x,d.x) ||
                Math.Max(a.y,b.y)<Math.Min(c.y,d.y) || Math.Min(a.y,b.y)>Math.Max(c.y,d.y)) return false;
            return XY.Cross(a,b,c)*XY.Cross(a,b,d) <= 0 && XY.Cross(c,d,a)*XY.Cross(c,d,b) <= 0;
        }
        public static void Validate(XY[] polygon)
        {
            if (polygon == null || polygon.Length < 3) throw new Exception("Draw at least 3 road points.");
            double area = 0;
            int n = polygon.Length;
            for (int i=0; i<n; i++)
            {
                XY a = polygon[i], b = polygon[(i+1)%n];
                if (!a.OnImage || (Math.Abs(a.x-b.x) + Math.Abs(a.y-b.y)) < 0.0002)
                    throw new Exception("Invalid or repeated road point.");
                area += a.x*b.y - b.x*a.y;
                for (int j=i+2; j<n; j++)
                    if (!(i==0 && j==n-1) && Touch(a,b,polygon[j],polygon[(j+1)%n]))
                        throw new Exception("The road outline crosses itself. Follow the perimeter.");
            }
            if (Math.Abs(area) < 0.00001) throw new Exception("Road outline is too small.");
        }
    }

    // Least squares planar homography, 4-12 correspondence pairs. Centering and scaling
    // avoid ill conditioning when a narrow strip of the video covers most of the map.
    public sealed class Warp
    {
        readonly double[] m;
        public double rms, worst;
        public int worstIndex;
        Warp(double[] matrix) { m = matrix; }
        public static Warp Scheme()
        {
            return Fit(new[] {Road.Pixel(1260,300), Road.Pixel(1590,300), Road.Pixel(1325,540), Road.Pixel(0,540)},
                       new[] {new XY(.90f,.35f), new XY(.90f,.65f), new XY(.27f,.65f), new XY(.27f,.35f)}, 1280,720);
        }
        static double[] Multiply(double[] a, double[] b)
        {
            var m = new double[9];
            for(int i=0;i<3;i++) for(int j=0;j<3;j++)
                for(int k=0;k<3;k++) m[3*i+j] += a[3*i+k]*b[3*k+j];
            return m;
        }
        static double[] Normalizer(XY[] p, bool inverse)
        {
            double x=0, y=0, s=0;
            foreach(var a in p) { x+=a.x; y+=a.y; }
            x/=p.Length; y/=p.Length;
            foreach (var a in p) s+=Math.Sqrt((a.x-x)*(a.x-x)+(a.y-y)*(a.y-y));
            if (s/p.Length < 1e-5) throw new Exception("Control points are too close.");
            s=Math.Sqrt(2)*p.Length/s;
            return inverse ? new double[]{1/s,0,x,0,1/s,y,0,0,1} : new double[]{s,0,-s*x,0,s,-s*y,0,0,1};
        }
        public static Warp Fit(XY[] from, XY[] to, int width, int height)
        {
            if (from==null || to==null || from.Length!=to.Length || from.Length<4)
                throw new Exception("Match 4 or more pairs on the road plane.");
            var n1=Normalizer(from,false);
            var n2=Normalizer(to,false);
            var sys=new double[8,9];
            for(int i=0;i<from.Length;i++)
            {
                double x=n1[0]*from[i].x+n1[2], y=n1[4]*from[i].y+n1[5];
                double u=n2[0]*to[i].x+n2[2], v=n2[4]*to[i].y+n2[5];
                double[] a={x,y,1,0,0,0,-x*u,-y*u,u}, b={0,0,0,x,y,1,-x*v,-y*v,v};
                for(int r=0;r<8;r++) for(int c=0;c<=8;c++) sys[r,c]+=a[r]*a[c]+b[r]*b[c];
            }
            for(int i=0;i<8;i++)
            {
                int best=i;
                for (int r=i+1;r<8;r++) if(Math.Abs(sys[r,i])>Math.Abs(sys[best,i])) best=r;
                if (Math.Abs(sys[best,i]) < 1e-8) throw new Exception("Spread points across both curbs, near and far.");
                for(int c=i;c<=8;c++) {double t=sys[i,c];sys[i,c]=sys[best,c];sys[best,c]=t;}
                double d=sys[i,i];
                for(int c=i;c<=8;c++)sys[i,c]/=d;
                for(int r=0;r<8;r++) if(r!=i)
                {
                    double f=sys[r,i];
                    for(int c=i;c<=8;c++)sys[r,c]-=f*sys[i,c];
                }
            }
            var h=new double[9]; h[8]=1;
            for(int i=0;i<8;i++) h[i]=sys[i,8];
            var w=new Warp(Multiply(Normalizer(to,true),Multiply(h,n1)));
            double det=w.m[0]*(w.m[4]*w.m[8]-w.m[5]*w.m[7])-w.m[1]*(w.m[3]*w.m[8]-w.m[5]*w.m[6])
                        +w.m[2]*(w.m[3]*w.m[7]-w.m[4]*w.m[6]);
            if (Math.Abs(det) < 1e-10 || double.IsNaN(det)) throw new Exception("Degenerate perspective fit.");
            for(int i=0;i<from.Length;i++)
            {
                XY q = w.Apply(from[i]);
                double e=Math.Sqrt(Math.Pow((q.x-to[i].x)*width,2)+Math.Pow((q.y-to[i].y)*height,2));
                if (double.IsNaN(e) || double.IsInfinity(e)) throw new Exception("Invalid map projection.");
                w.rms+=e*e;
                if(e>w.worst){w.worst=e;w.worstIndex=i+1;}
            }
            w.rms=Math.Sqrt(w.rms/from.Length);
            return w;
        }
        double Scale(XY p) { return m[6]*p.x + m[7]*p.y + m[8]; }
        public XY Apply(XY p)
        {
            double z=Scale(p);
            if(Math.Abs(z)<1e-9) return new XY(float.NaN,float.NaN);
            return new XY((float)((m[0]*p.x+m[1]*p.y+m[2])/z), (float)((m[3]*p.x+m[4]*p.y+m[5])/z));
        }
        public XY[] ProjectPolygon(XY[] polygon)
        {
            var result=new XY[polygon.Length];
            for(int i=0;i<polygon.Length;i++)
            {
                if (Scale(polygon[i])*Scale(polygon[0])<=0) throw new Exception("Projection crosses the horizon. Check pairs.");
                var p=Apply(polygon[i]);
                if(!(Math.Abs(p.x)<12 && Math.Abs(p.y)<12)) throw new Exception("Projection leaves the map. Check pairs.");
                result[i]=p;
            }
            return result;
        }
    }

    public struct Observation
    {
        public int frame, id;
        public XY foot;
        public float score;
        public int vote;
        public Observation(int n, int track, XY point, float confidence, int bike)
        { frame=n; id=track; foot=point; score=confidence; vote=bike; }
    }
    [Serializable]
    public class Run
    {
        public int schema, startFrame, frames, width, height, referenceFrame, imgsz;
        public string source, cameraKey, status;
        public bool riderCheck;
        public float fps;
    }
    public class PathData
    {
        public int id, checkedBikes, positiveBikes;
        public readonly List<Observation> rows = new List<Observation>();
        public bool SuspectedRider { get { return positiveBikes>=3 && positiveBikes>=checkedBikes*0.55; } }
    }
    public class Dataset
    {
        public readonly Dictionary<int,PathData> tracks=new Dictionary<int,PathData>();
        public int rowCount;
        public void Add(Observation o)
        {
            PathData path;
            if(!tracks.TryGetValue(o.id,out path)) tracks[o.id]=path=new PathData {id=o.id};
            if(path.rows.Count>0 && path.rows[path.rows.Count-1].frame>=o.frame)
                throw new FormatException("Duplicate ID or unordered frames in tracks.csv");
            path.rows.Add(o); rowCount++;
            if(o.vote>=0) {path.checkedBikes++;path.positiveBikes+=o.vote;}
        }
        public static Dataset Read(string file,Run info)
        {
            var data=new Dataset();
            var inv=CultureInfo.InvariantCulture;
            using (var rd=new StreamReader(file))
            {
                if(rd.ReadLine()!="frame,id,left,top,right,bottom,score,rider") throw new FormatException("Unexpected tracks.csv header");
                string line;
                while((line=rd.ReadLine())!=null)
                {
                    if(line.Length==0)continue;
                    var a=line.Split(',');
                    if(a.Length!=8)throw new FormatException("Invalid tracks.csv row "+(data.rowCount+2));
                    int frame=int.Parse(a[0],inv), id=int.Parse(a[1],inv), vote=int.Parse(a[7],inv);
                    float l=float.Parse(a[2],inv),t=float.Parse(a[3],inv),r=float.Parse(a[4],inv),b=float.Parse(a[5],inv);
                    float score=float.Parse(a[6],inv);
                    var foot=new XY((l+r)*0.5f/info.width,b/info.height);
                    if (!foot.OnImage || !(l<r && t<b) || id<0 || frame<info.startFrame ||
                        frame>=info.startFrame+info.frames || vote < -1 || vote>1 || !(score>=0 && score<=1))
                        throw new FormatException("Out-of-range value at tracks.csv line "+(data.rowCount+2));
                    data.Add(new Observation(frame,id,foot,score,vote));
                }
            }
            return data;
        }
    }
}
