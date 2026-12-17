using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Video;

using RoadHeat;

namespace RoadHeat.Wind
{
    public partial class WindRoadView : MonoBehaviour
    {
        [Tooltip("Folder that contains latest.txt and export directories")]
        public string dataRoot=@"F:\Universitet\walking-yolo-project\unity_data";
        [Tooltip("Optional directory containing run.json, tracks.csv and reference.png")]
        public string specificRun="";
        [Tooltip("Optional aerial photo (PNG or JPG). Use the same image for every run.")]
        public string customMap="";
        public bool useVideo=true;
        const string Credits="Esri World Imagery  /  Denmark_2012  /  © Esri and its licensors";
        string folder, settingsPath, choicesPath, photoKey;
        string notice="", fault="", videoNote="";
        bool demo, bridge, builtIn, playing, final=true, loading;
        double nowFrame;
        int frame, lastFrame;
        Run info;
        Setup config;
        Choices choices;
        Dataset data;
        Study study;
        WindTracks registered;
        bool correctionOn;
        XY[] liveRoadBuffer;
        Texture2D still, overhead, camHeat, topHeat;
        VideoPlayer player;
        bool videoPrepared, pendingSeek, startAfterSeek, showVideo;
        float waitingSince;
        float aspect, mapAspect;
        int mapW, mapH;
        int generation;
        enum Tab { Camera, Map, Road, Align, Review, Check }
        Tab tab;
        readonly List<XY> draft=new List<XY>(), draftImage=new List<XY>(), draftMap=new List<XY>();

        void Start()
        {
            var cam=GetComponent<Camera>();
            if(cam==null && Camera.main==null)
            {
                cam=gameObject.AddComponent<Camera>();
                cam.clearFlags=CameraClearFlags.SolidColor;
                cam.backgroundColor=new Color(.025f,.045f,.07f);
                cam.cullingMask=0;
            }
            Open();
        }
        static Texture2D ReadImage(string file)
        {
            var tex=new Texture2D(2,2,TextureFormat.RGBA32,false);
            if(!ImageConversion.LoadImage(tex,File.ReadAllBytes(file),false))
            {Destroy(tex);throw new Exception("Image must be JPG or PNG: "+file);}
            tex.wrapMode=TextureWrapMode.Clamp;
            return tex;
        }
        static void DisposeTexture(ref Texture2D t){if(t!=null)Destroy(t);t=null;}
        void Release()
        {
            if(player!=null){player.Stop();player.prepareCompleted-=Prepared;player.seekCompleted-=SeekDone;
                player.errorReceived-=VideoError;Destroy(player);player=null;}
            DisposeTexture(ref still);DisposeTexture(ref overhead);
            DisposeTexture(ref camHeat);DisposeTexture(ref topHeat);
            DisposeTexture(ref testFrame);DisposeTexture(ref testPhoto);
            videoPrepared=pendingSeek=playing=showVideo=false;
            videoNote="";
        }
        void OnDestroy(){generation++;Release();}
        static T Read<T>(string file){return JsonUtility.FromJson<T>(File.ReadAllText(file));}
        static void Write(string file,object obj)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string tmp=file+".tmp";
            File.WriteAllText(tmp,JsonUtility.ToJson(obj,true));
            if(!File.Exists(file)) File.Move(tmp,file);
            else
            {
                try { File.Replace(tmp,file,null); }
                catch(IOException) { File.Copy(tmp,file,true);File.Delete(tmp); }
            }
        }
        async void Open()
        {
            if(loading)return;
            int seq=++generation;
            Release(); loading=true;study=null;data=null;
            registered=null;correctionOn=false;
            fault=notice="";tab=Tab.Camera;final=true;probe=Road.Pixel(1385,413);
            try
            {
                string windRoot=Environment.GetEnvironmentVariable("ROADHEAT_DATA");
                string root=string.IsNullOrWhiteSpace(windRoot)?dataRoot:windRoot;
                dataRoot=root;
                string windPointer=Path.Combine(root,"wind_latest.txt");
                string pointer=File.Exists(windPointer)?windPointer:Path.Combine(root,"latest.txt");
                demo=string.IsNullOrWhiteSpace(specificRun) && !File.Exists(pointer);
                bridge=builtIn=false;
                if(demo)
                {
                    XY[] outline;
                    data=Example.Create(out info,out outline);
                    config=new Setup {road=outline,estimated=true,roadChecked=true};
                    choices=new Choices();
                    folder=Path.Combine(Application.persistentDataPath,"RoadHeatDemo");
                    settingsPath=Path.Combine(folder,"setup.json");
                    choicesPath=Path.Combine(folder,"review.json");
                    notice="DEMO   /   Run 03_WIND_TEST.cmd on a completed RoadHeat export, then click Reload.";
                }
                else
                {
                    folder=string.IsNullOrWhiteSpace(specificRun)?Path.Combine(dataRoot,File.ReadAllText(pointer).Trim()):specificRun;
                    string motionFile=Path.Combine(folder,"motion.csv");
                    if(File.Exists(motionFile))
                    {
                        var parent=Directory.GetParent(folder);
                        if(parent==null || parent.Name!="camera_motion" || parent.Parent==null)
                            throw new Exception("Open a wind job inside its original export directory.");
                        folder=parent.Parent.FullName;
                    }
                    else
                    {
                        if(string.IsNullOrWhiteSpace(specificRun) && pointer==windPointer)
                            throw new Exception("Selected wind job is missing. Run 03_WIND_TEST.cmd again.");
                        motionFile=null;
                    }
                    info=Read<Run>(Path.Combine(folder,"run.json"));
                    if(info==null || info.schema!=1 || info.frames<=0 || !(info.fps>0) ||
                        info.width<=0 || info.height<=0 || info.status!="completed")
                        throw new Exception("Select a completed export generated with export_unity.py.");
                    bridge=Path.GetFileNameWithoutExtension(info.source).ToUpperInvariant()=="C0027" &&
                           info.width==1920 && info.height==1080;
                    still=ReadImage(Path.Combine(folder,"reference.png"));
                    if(still.width!=info.width || still.height!=info.height)throw new Exception("Reference and CSV sizes disagree.");
                    string image=customMap;
                    if(string.IsNullOrWhiteSpace(image))
                        foreach(string name in new[]{"map.png","map.jpg","map.jpeg"})
                            if(File.Exists(Path.Combine(dataRoot,name))){image=Path.Combine(dataRoot,name);break;}
                    if(string.IsNullOrWhiteSpace(image) && bridge)
                    {
                        image=Path.Combine(Application.streamingAssetsPath,"RoadHeat","Tietgens.jpg");
                        builtIn=File.Exists(image);
                        if(!builtIn)image="";
                    }
                    photoKey="none";
                    if(!string.IsNullOrWhiteSpace(image))
                    {
                        overhead=ReadImage(image);
                        using(var hash=System.Security.Cryptography.SHA256.Create())
                            photoKey=BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(image))).Replace("-","").Substring(0,16);
                    }
                    settingsPath=Path.Combine(dataRoot,"calibration_"+info.cameraKey+"_"+photoKey+".json");
                    choicesPath=Path.Combine(folder,"review.json");
                    config=File.Exists(settingsPath)?Read<Setup>(settingsPath):Defaults();
                    if(config.mapKey!=photoKey)config=Defaults();
                    choices=File.Exists(choicesPath)?Read<Choices>(choicesPath):new Choices();
                    string csv=Path.Combine(folder,"tracks.csv"); Run run=info;
                    var parsed=await Task.Run(()=>WindTracks.Load(csv,motionFile,run));
                    if(this==null || seq!=generation)return;
                    registered=parsed;
                    correctionOn=parsed.Available;
                    data=correctionOn ? parsed.aligned : parsed.original;
                    info.startFrame=parsed.first;
                    info.frames=parsed.count;
                    if(correctionOn)
                    {
                        string report=Path.Combine(parsed.job,"wind_report.json");
                        if(File.Exists(report))
                        {
                            var windInfo=Read<WindReport>(report);
                            if(windInfo!=null && File.Exists(windInfo.source))info.source=windInfo.source;
                        }
                    }
                    notice=parsed.Available?parsed.Description(correctionOn):"Run 03_WIND_TEST.cmd and click Reload.";
                }
                aspect=info.width/(float)info.height;
                mapW=overhead!=null?overhead.width:1280;
                mapH=overhead!=null?overhead.height:720;
                mapAspect=(float)mapW/mapH;
                lastFrame=info.startFrame+info.frames-1;
                frame=lastFrame;nowFrame=frame;
                var result=await Compute(config,choices);
                if(this==null || seq!=generation)return;
                Install(result);
                if(!demo && useVideo && File.Exists(info.source))
                {
                    player=gameObject.AddComponent<VideoPlayer>();
                    player.playOnAwake=false; player.isLooping=false;
                    player.renderMode=VideoRenderMode.APIOnly;
                    player.audioOutputMode=VideoAudioOutputMode.None;
                    player.source=VideoSource.Url;
                    player.url=new Uri(info.source).AbsoluteUri;
                    player.prepareCompleted+=Prepared; player.errorReceived+=VideoError;
                    player.seekCompleted+=SeekDone; player.Prepare();
                }
                else if(!demo) videoNote="Still frame playback";
            }
            catch(Exception e){if(this!=null){fault=e.GetBaseException().Message;Debug.LogException(e);}}
            finally{if(this!=null && seq==generation)loading=false;}
        }
        Setup Defaults()
        {
            var cfg=bridge ? Setup.Bridge() : new Setup {road=new[]{new XY(.3f,.3f),new XY(.7f,.3f),new XY(.95f,.9f),new XY(.05f,.9f)}};
            if(!builtIn){cfg.image=cfg.aerial=null;cfg.estimated=false;}
            cfg.mapKey=photoKey;
            return cfg;
        }
        static HashSet<int> Ids(string text)
        {
            var set=new HashSet<int>();
            foreach(var value in (text??"").Split(new[]{',',' ',';','\t'},StringSplitOptions.RemoveEmptyEntries))
            {
                int id;
                if(!int.TryParse(value,out id) || id<0)throw new Exception("Use ID numbers separated by commas.");
                set.Add(id);
            }
            return set;
        }
        Task<Study> Compute(Setup cfg, Choices rules)
        {
            var skip=Ids(rules.remove);var keep=Ids(rules.keep);
            if(skip.Overlaps(keep))throw new Exception("The same ID cannot be skipped and kept.");
            Warp warp=null;
            if(demo)warp=Example.Scheme();
            else if(overhead!=null && cfg.image!=null && cfg.image.Length>=4)
                warp=Warp.Fit(cfg.image,cfg.aerial,mapW,mapH);
            else if(overhead==null && bridge)warp=Warp.Scheme();
            var set=data;var plane=cfg.road;var a=aspect;var b=mapAspect;bool filter=rules.filterRiders;
            return Task.Run(()=>Study.Build(set,plane,warp,a,b,filter,skip,keep));
        }
        void Install(Study result)
        {
            study=result;
            DisposeTexture(ref camHeat);DisposeTexture(ref topHeat);
            camHeat=HeatTexture(study.camera);topHeat=study.map==null?null:HeatTexture(study.map);
            draft.Clear();draftImage.Clear();draftMap.Clear();
            draft.AddRange(config.road);
            if(config.image!=null)draftImage.AddRange(config.image);
            if(config.aerial!=null)draftMap.AddRange(config.aerial);
            Final();
        }
        async void Apply(Setup next,Choices rules,Tab destination)
        {
            if(loading)return;
            loading=true;fault="";
            try
            {
                var result=await Compute(next,rules);
                if(this==null)return;
                if(!demo){Write(settingsPath,next);Write(choicesPath,rules);}
                config=next;choices=rules;Install(result);tab=destination;
                notice=demo?"DEMO   /   Synthetic data":"Saved. Recalculated from the same tracks.";
            }
            catch(Exception e){if(this!=null)fault=e.GetBaseException().Message;}
            finally{if(this!=null)loading=false;}
        }
        async void ToggleMotion()
        {
            if(loading || registered==null || !registered.Available)return;
            bool next=!correctionOn;
            Pause();
            loading=true;
            var old=data;
            data=next?registered.aligned:registered.original;
            try
            {
                var result=await Compute(config,choices);
                if(this==null)return;
                correctionOn=next;
                Install(result);
                fault="";notice=registered.Description(correctionOn);
            }
            catch(Exception e){if(this!=null){data=old;fault=e.GetBaseException().Message;}}
            finally{if(this!=null)loading=false;}
        }
        void Prepared(VideoPlayer vp){videoPrepared=true;videoNote="Video ready";}
        void VideoError(VideoPlayer vp,string message)
        {
            videoPrepared=showVideo=pendingSeek=false;
            videoNote="Still frame playback";
            Debug.LogWarning("Video playback unavailable. Using reference.png. "+message);
        }
        void SeekDone(VideoPlayer vp)
        {
            if(!pendingSeek)return;
            pendingSeek=false;showVideo=!final;
            if(startAfterSeek && !final && playing)vp.Play();
        }
        void Seek(int value,bool play)
        {
            frame=Mathf.Clamp(value,info.startFrame,lastFrame);nowFrame=frame;final=false;playing=play;
            if(!videoPrepared || player==null)return;
            player.Pause();
            startAfterSeek=play;
            if(Math.Abs(player.time-frame/(double)info.fps)<.5/info.fps && player.texture!=null)
            {pendingSeek=false;showVideo=true;if(play)player.Play();return;}
            pendingSeek=true;waitingSince=Time.realtimeSinceStartup;
            showVideo=false;player.time=frame/(double)info.fps;
        }
        void Pause()
        {
            playing=false;startAfterSeek=false;
            if(player!=null && videoPrepared)player.Pause();
        }
        void Final()
        {
            Pause();final=true;nowFrame=frame=lastFrame;
            pendingSeek=false;showVideo=false;
        }
        void Update()
        {
            if(loading || study==null)return;
            if(pendingSeek)
            {
                if(Time.realtimeSinceStartup-waitingSince>4) VideoError(player,"seek timeout");
                return;
            }
            if(!playing || final)return;
            if(videoPrepared && showVideo && player!=null && player.texture!=null)
            {
                nowFrame=player.time*info.fps;
                if(!player.isPlaying && nowFrame>=lastFrame-2) {Final();return;}
            }
            else nowFrame+=Time.unscaledDeltaTime*info.fps;
            frame=Mathf.Clamp((int)Math.Round(nowFrame),info.startFrame,lastFrame);
            if(frame>=lastFrame)Final();
        }
        void Export()
        {
            fault="";
            try
            {
                Final();
                string dest=Path.Combine(folder,"exports",DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
                Directory.CreateDirectory(dest);
                study.Save(dest,info,mapW,mapH,overhead!=null);
                Write(Path.Combine(dest,"calibration.json"),config);
                Write(Path.Combine(dest,"review.json"),choices);
                Write(Path.Combine(dest,"run.json"),info);
                string type=demo?"DEMO":overhead==null?"SCHEME":config.estimated?"ESTIMATED":"MANUAL FIT";
                string attrib=builtIn?Credits:"";
                string summary=string.Format(CultureInfo.InvariantCulture,
                    "{0}\nDistinct IDs on road: {1}\nOn-road samples: {2}\nRemoved IDs: {3}\nOutside map: {4}\n"+
                    "Each visible ID is counted once, including first sightings on the road.\n"+
                    "Footpoint = bottom center of person box. Only on-road observations are used.\n"+
                    "Heat = local number of distinct IDs with Gaussian falloff, relative scale per view.\n"+
                    "Track IDs can split or switch. Rider flags are approximate. No position accuracy is implied.\n"+
                    "Manual road check: {5}\n{6}\n",type,study.paths.Count,study.roadSamples,study.filtered,
                    study.map!=null?study.map.offImage:0,config.roadChecked,attrib);
                if(registered!=null && registered.Available)
                {
                    summary+=registered.Description(correctionOn)+"\n";
                    summary+="Selected interval: source frames "+registered.first+".."+(registered.first+registered.count-1)+"\n";
                    summary+="Motion file: "+Path.Combine(registered.job,"motion.csv")+"\n";
                    if(correctionOn)summary+="foot_x_px and foot_y_px are in the saved reference frame. "+
                        registered.unregisteredPoints+" observations omitted because camera registration was unavailable.\n";
                    string report=Path.Combine(registered.job,"wind_report.json");
                    if(File.Exists(report))File.Copy(report,Path.Combine(dest,"wind_report.json"));
                }
                File.WriteAllText(Path.Combine(dest,"summary.txt"),summary);
                SaveLayer(dest,"camera",still,study.camera,config.road,info.width,info.height);
                if(study.map!=null)SaveLayer(dest,overhead==null?"scheme":"map",overhead,study.map,study.projectedRoad,mapW,mapH);
                notice="Saved in "+Path.GetFileName(folder)+@"\exports\"+Path.GetFileName(dest);
                Application.OpenURL(new Uri(dest+Path.DirectorySeparatorChar).AbsoluteUri);
            }
            catch(Exception ex){fault=ex.Message;}
        }
    }
}
