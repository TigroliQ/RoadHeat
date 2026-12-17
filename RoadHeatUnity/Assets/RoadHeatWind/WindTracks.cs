using System;
using System.Globalization;
using System.IO;

namespace RoadHeat.Wind
{
    // Both coordinate systems have a top-left origin. Matrices on disk use original pixels.
    public struct FramePose
    {
        public bool valid;
        public double a, b, x, c, d, y;
        public XY ToReference(XY point, int width, int height)
        {
            double u = point.x * width, v = point.y * height;
            return new XY((float)((a*u+b*v+x)/width), (float)((c*u+d*v+y)/height));
        }
        public XY ToSource(XY point, int width, int height)
        {
            double u = point.x * width-x, v = point.y * height-y, det = a*d-b*c;
            return new XY((float)((d*u-b*v)/(det*width)), (float)((a*v-c*u)/(det*height)));
        }
    }

    [Serializable]
    public class WindReport { public string source; }

    public sealed class WindTracks
    {
        const string Header = "frame,valid,m00,m01,tx,m10,m11,ty,inliers,checks,before_px,after_px,far_checks,far_before_px,far_after_px";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public int first, count, skippedFrames, outsidePoints, unregisteredPoints;
        public string job;
        public FramePose[] poses;
        public Dataset original, aligned;
        public bool Available { get { return poses != null; } }

        static int Number(string s) { return int.Parse(s, Inv); }
        static double Coefficient(string s)
        {
            double v = double.Parse(s, Inv);
            if(double.IsNaN(v) || double.IsInfinity(v))throw new FormatException("Invalid motion coefficient.");
            return v;
        }
        static FramePose ParseRow(string line, int expected)
        {
            if(line == null)throw new EndOfStreamException("Incomplete motion file.");
            string[] row = line.Split(',');
            if(row.Length!=15 || Number(row[0])!=expected || (row[1]!="0" && row[1]!="1"))
                throw new FormatException("Unexpected motion row at source frame "+expected+".");
            if(row[1]=="0")return default(FramePose);
            var pose = new FramePose {valid=true, a=Coefficient(row[2]), b=Coefficient(row[3]),
                x=Coefficient(row[4]), c=Coefficient(row[5]), d=Coefficient(row[6]), y=Coefficient(row[7])};
            if(pose.a*pose.d-pose.b*pose.c<0.25)throw new FormatException("Degenerate camera transform.");
            return pose;
        }
        void ReadPoses(string file, Run run)
        {
            using(var reader = new StreamReader(file))
            {
                string[] head = (reader.ReadLine() ?? "").Split(',');
                if(head.Length!=9 || head[0]!="ROADHEAT_WIND_1" || head[1]!=run.cameraKey ||
                   Number(head[2])!=run.width || Number(head[3])!=run.height || Number(head[4])!=run.startFrame ||
                   Number(head[5])!=run.frames || Number(head[6])!=run.referenceFrame || reader.ReadLine()!=Header)
                    throw new FormatException("The selected motion file belongs to a different export.");
                first=Number(head[7]); count=Number(head[8]);
                if(count<1 || first<run.startFrame || (long)first+count>(long)run.startFrame+run.frames)
                    throw new FormatException("Motion interval is outside the export.");
                poses = new FramePose[count];
                for(int i=0; i<count; i++)
                {
                    poses[i]=ParseRow(reader.ReadLine(),first+i);
                    if(!poses[i].valid)skippedFrames++;
                }
                if(reader.ReadLine()!=null)throw new FormatException("Unexpected trailing motion data.");
            }
        }
        public static WindTracks Load(string csv, string motion, Run run)
        {
            var tracks = new WindTracks {first=run.startFrame,count=run.frames};
            var all = Dataset.Read(csv,run);
            if(motion==null){tracks.original=all;return tracks;}
            tracks.job=Path.GetDirectoryName(motion);
            tracks.ReadPoses(motion,run);
            bool whole=tracks.first==run.startFrame && tracks.count==run.frames;
            tracks.original=whole ? all : new Dataset();
            tracks.aligned=new Dataset();
            foreach(var path in all.tracks.Values)
            {
                foreach(var obs in path.rows)
                {
                    int i=obs.frame-tracks.first;
                    if(i<0 || i>=tracks.count)continue;
                    if(!whole)tracks.original.Add(obs);
                    if(!tracks.poses[i].valid){tracks.unregisteredPoints++;continue;}
                    var p=tracks.poses[i].ToReference(obs.foot,run.width,run.height);
                    if(!p.OnImage){tracks.outsidePoints++;continue;}
                    tracks.aligned.Add(new Observation(obs.frame,obs.id,p,obs.score,obs.vote));
                }
            }
            // Camera confidence must not alter the optional rider classifier.
            foreach(var path in tracks.aligned.tracks.Values)
            {
                var before=tracks.original.tracks[path.id];
                path.checkedBikes=before.checkedBikes;
                path.positiveBikes=before.positiveBikes;
            }
            return tracks;
        }
        public string Description(bool on)
        {
            if(!Available)return "Camera compensation unavailable";
            if(!on)return "Camera compensation OFF | raw coordinates";
            return "Camera compensation ON | aligned "+(count-skippedFrames)+"/"+count+
                   " frames | skipped "+skippedFrames+" | "+outsidePoints+" points outside reference";
        }
    }
}
