using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

using RoadHeat;

namespace RoadHeat.Wind
{
    public partial class WindRoadView
    {
        static readonly Color Ink=RGB(11,19,32),Panel=RGB(21,34,51),Card=RGB(31,48,68),
            Accent=RGB(67,223,191),Soft=RGB(161,187,209),Bright=RGB(236,245,251),
            Gold=RGB(255,200,94),Error=RGB(255,125,124);
        static Color RGB(int r,int g,int b){return new Color(r/255f,g/255f,b/255f,1);}
        float scale,ox,oy;
        GUIStyle label, strong, centered, edit;
        int drag=-1;
        bool drawing, onMap, dirtyPairs;
        Choices review;
        XY probe=Road.Pixel(1385,413);
        Texture2D testFrame,testPhoto;
        Warp probeWarp;
        XY[] probeBorder,probeMapped;
        static readonly Rect window=new Rect(26,123,1032,580);
        Rect Px(Rect r){return new Rect(ox+r.x*scale,oy+r.y*scale,r.width*scale,r.height*scale);}
        void Fill(Rect r,Color color)
        {
            var old=GUI.color;GUI.color=color;GUI.DrawTexture(Px(r),Texture2D.whiteTexture);GUI.color=old;
        }
        void Txt(float x,float y,float w,float h,string text,int size,Color color,bool bold=false,bool center=false)
        {
            GUIStyle s=center?centered:(bold?strong:label);
            s.normal.textColor=color; s.fontSize=Math.Max(9,Mathf.RoundToInt(size*scale));
            GUI.Label(Px(new Rect(x,y,w,h)),text,s);
        }
        bool Btn(float x,float y,float w,float h,string text,bool solid=false,bool enabled=true)
        {
            var r=new Rect(x,y,w,h);var box=Px(r);
            bool hover=box.Contains(Event.current.mousePosition);
            Fill(r,!enabled?Card:solid?(hover?RGB(117,242,215):Accent):(hover?RGB(53,78,101):Card));
            Txt(x+2,y,w-4,h,text,15,!enabled?Soft:solid?Ink:Bright,true,true);
            return enabled && GUI.Button(box,GUIContent.none,GUIStyle.none);
        }
        static Rect Fit(Rect r,float a)
        {
            float w=Math.Min(r.width,r.height*a), h=w/a;
            return new Rect(r.center.x-w*.5f,r.center.y-h*.5f,w,h);
        }
        static Vector2 ScreenPoint(Rect r, XY p) {return new Vector2(r.x+p.x*r.width,r.y+p.y*r.height);}
        void Line(Vector2 a,Vector2 b,Color color,float width=2)
        {
            if((a-b).sqrMagnitude<.0001f)return;
            var m=GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y-a.y,b.x-a.x)*Mathf.Rad2Deg,
                new Vector2(ox+a.x*scale,oy+a.y*scale));
            Fill(new Rect(a.x,a.y-width*.5f,Vector2.Distance(a,b),width),color);
            GUI.matrix=m;
        }
        static bool Clip(ref XY a,ref XY b)
        {
            float dx=b.x-a.x,dy=b.y-a.y,lo=0,hi=1;
            for(int i=0;i<4;i++)
            {
                float p=i==0?-dx:i==1?dx:i==2?-dy:dy;
                float q=i==0?a.x:i==1?1-a.x:i==2?a.y:1-a.y;
                if(Mathf.Abs(p)<1e-8f){if(q<0)return false;continue;}
                if(p<0)lo=Math.Max(lo,q/p);else hi=Math.Min(hi,q/p);
                if(lo>hi)return false;
            }
            b=new XY(a.x+hi*dx,a.y+hi*dy);a=new XY(a.x+lo*dx,a.y+lo*dy);
            return true;
        }
        void Outline(Rect r,IList<XY> points,Color color,bool closed=true)
        {
            if(points==null || points.Count<2)return;
            for(int i=0;i<points.Count-(closed?0:1);i++)
            {
                XY a=points[i],b=points[(i+1)%points.Count];
                if(Clip(ref a,ref b))Line(ScreenPoint(r,a),ScreenPoint(r,b),color);
            }
        }
        void Pin(Rect area,XY position,int id,Color c)
        {
            if(!position.OnImage)return;
            Vector2 v=ScreenPoint(area,position);
            Fill(new Rect(v.x-6,v.y-6,12,12),Ink);Fill(new Rect(v.x-4,v.y-4,8,8),c);
            int width=id>99?55:33;
            float x=Mathf.Clamp(v.x+6,area.x,area.xMax-width),y=Mathf.Clamp(v.y-23,area.y,area.yMax-21);
            Fill(new Rect(x,y,width,21),Ink);Txt(x,y,width,21,id.ToString(),13,c,true,true);
        }
        void Base(Rect r,Texture source,XY[] outline)
        {
            if(source!=null){GUI.DrawTexture(Px(r),source,ScaleMode.StretchToFill,false);return;}
            Fill(r,RGB(14,32,49));
            for(int i=1;i<20;i++)Fill(new Rect(r.x+i*r.width/20,r.y,1,r.height),Card);
            for(int j=1;j<12;j++)Fill(new Rect(r.x,r.y+j*r.height/12,r.width,1),Card);
            if(outline!=null)Outline(r,outline,Soft);
            if(demo && outline!=null && outline.Length==4)
            {
                Vector2 a=(ScreenPoint(r,outline[0])+ScreenPoint(r,outline[1]))/2;
                Vector2 b=(ScreenPoint(r,outline[2])+ScreenPoint(r,outline[3]))/2;
                for(int i=0;i<30;i+=2)Line(Vector2.Lerp(a,b,i/30f),Vector2.Lerp(a,b,(i+1)/30f),Soft,2);
            }
        }
        void View(bool map)
        {
            Rect r=Fit(window,map?mapAspect:aspect);
            Texture bg=map?overhead:still;
            bool live=!map && !final && showVideo && player!=null && player.texture!=null;
            if(live)bg=player.texture;
            long decoded=live?player.frame:-1;
            int visibleFrame=decoded>=info.startFrame && decoded<=lastFrame ? (int)decoded : frame;
            bool moveOverlay=live && correctionOn && registered!=null && registered.Available;
            var pose=moveOverlay?registered.poses[visibleFrame-registered.first]:default(FramePose);
            XY Position(XY referencePoint)
            {
                if(map)return study.transform.Apply(referencePoint);
                return moveOverlay?pose.ToSource(referencePoint,info.width,info.height):referencePoint;
            }
            XY[] poly=map?study.projectedRoad:config.road;
            Base(r,bg,poly);
            if(moveOverlay)
            {
                if(!pose.valid)
                {
                    Fill(new Rect(132,364,821,51),Ink);
                    Txt(140,365,805,49,"Camera motion unavailable for this frame",19,Gold,true,true);
                    return;
                }
                if(liveRoadBuffer==null || liveRoadBuffer.Length!=poly.Length)liveRoadBuffer=new XY[poly.Length];
                for(int i=0;i<poly.Length;i++)liveRoadBuffer[i]=pose.ToSource(poly[i],info.width,info.height);
                poly=liveRoadBuffer;
            }
            if(poly==null)
            {
                Fill(new Rect(160,375,760,50),Ink);
                Txt(160,375,760,50,"Use Align to match the video to your photo.",19,Gold,true,true);return;
            }
            if(final)GUI.DrawTexture(Px(r),map?topHeat:camHeat,ScaleMode.StretchToFill,true);
            Outline(r,poly,new Color(.3f,1,.84f,.78f));
            if(!final)
            {
                foreach(var path in study.paths)
                {
                    if(visibleFrame<path.First)break;
                    if(visibleFrame>path.Last)continue;
                    int at=path.IndexAt(visibleFrame);if(at<0)continue;
                    XY current=Position(path.points[at].foot);
                    XY prev=current;
                    for(int i=at-1;i>=Math.Max(0,at-20);i--)
                    {
                        if(path.points[i+1].frame!=path.points[i].frame+1)break;
                        var p=Position(path.points[i].foot);
                        if(!p.OnImage || !prev.OnImage)break;
                        var a=ScreenPoint(r,p);var b=ScreenPoint(r,prev);
                        if(Vector2.Distance(a,b)>r.width*.04f)break;
                        Line(a,b,Accent,2);prev=p;
                    }
                    Pin(r,current,path.id,Gold);
                }
            }
            if(demo || (map && builtIn))
            {
                string text=demo?"DEMO   /   Synthetic observations":Credits;
                Fill(new Rect(r.x+5,r.yMax-25,Math.Min(490,r.width-10),22),Ink);
                Txt(r.x+12,r.yMax-25,Math.Min(480,r.width-15),22,text,12,Soft);
            }
        }
        void EditPoints(Rect area,List<XY> list,bool pairs)
        {
            Event ev=Event.current;
            var r=Px(area);var m=ev.mousePosition;
            var pt=new XY(Mathf.Clamp01((m.x-r.x)/r.width),Mathf.Clamp01((m.y-r.y)/r.height));
            if(ev.type==EventType.MouseDown && ev.button==0 && r.Contains(m))
            {
                drag=-1;
                for(int i=0;i<list.Count;i++)
                    if(Vector2.Distance(ScreenPoint(r,list[i]),m)<Math.Max(7,12*scale)){drag=i;break;}
                if(drag<0)
                {
                    if(pairs)
                    {
                        if(!onMap && draftMap.Count==draftImage.Count && list.Count<12)
                        {draftImage.Add(pt);onMap=true;dirtyPairs=true;}
                        else if(onMap && draftImage.Count==draftMap.Count+1)
                        {draftMap.Add(pt);onMap=false;dirtyPairs=true;}
                    }
                    else if(drawing && list.Count<48)list.Add(pt);
                }
                ev.Use();
            }
            if(ev.type==EventType.MouseDrag && drag>=0 && drag<list.Count)
            {list[drag]=pt;if(pairs)dirtyPairs=true;ev.Use();}
            if(ev.type==EventType.MouseUp)drag=-1;
            if(!pairs)Outline(area,list,Accent);
            for(int i=0;i<list.Count;i++)Pin(area,list[i],i+1,pairs?Gold:Accent);
        }
        Setup CopySetup()
        {
            return new Setup {road=config.road,roadChecked=config.roadChecked,image=config.image,
                aerial=config.aerial,estimated=config.estimated,mapKey=config.mapKey};
        }
        void Select(Tab next)
        {
            if(loading || study==null)return;
            if(next==Tab.Check)
            {
                try
                {
                    if(demo)
                    {
                        var path=Path.Combine(Application.streamingAssetsPath,"RoadHeat");
                        if(testFrame==null)testFrame=ReadImage(Path.Combine(path,"Reference.png"));
                        if(testPhoto==null)testPhoto=ReadImage(Path.Combine(path,"Tietgens.jpg"));
                        var c=Setup.Bridge();
                        probeWarp=Warp.Fit(c.image,c.aerial,testPhoto.width,testPhoto.height);probeBorder=c.road;
                    }
                    else {probeWarp=study.transform;probeBorder=config.road;}
                    if(probeWarp==null)throw new Exception("Match aerial points in Align first.");
                    probeMapped=probeWarp.ProjectPolygon(probeBorder);
                }
                catch(Exception e){fault=e.Message;return;}
            }
            tab=next;drag=-1;fault="";
            if(next==Tab.Camera || next==Tab.Map)return;
            Pause();
            drawing=false;dirtyPairs=false;restored=false;onMap=false;
            draft.Clear();draft.AddRange(config.road);
            draftImage.Clear();draftMap.Clear();
            if(config.image!=null)draftImage.AddRange(config.image);
            if(config.aerial!=null)draftMap.AddRange(config.aerial);
            review=new Choices {filterRiders=choices.filterRiders,remove=choices.remove,keep=choices.keep};
        }
        void CheckView()
        {
            var input=demo?testFrame:still;
            var photo=demo?testPhoto:overhead;
            Rect left=Fit(new Rect(26,174,675,437),input.width/(float)input.height);
            Rect right=Fit(new Rect(731,174,675,437),photo.width/(float)photo.height);
            Fill(new Rect(26,123,1380,580),Ink);
            Txt(26,126,673,33,demo?"C0027   /   01:10   /   Reference only":"Recorded frame   /   "+Stamp(info.referenceFrame,info.fps),19,Bright,true);
            Txt(731,126,673,33,(demo || config.estimated)?"Bridge   /   Estimated alignment":"Aerial photo   /   Custom alignment",19,Gold,true);
            Base(left,input,probeBorder);Base(right,photo,probeMapped);
            Outline(left,probeBorder,Accent);Outline(right,probeMapped,Accent);
            var box=Px(left);var ev=Event.current;
            if(ev.type==EventType.MouseDown && ev.button==0 && box.Contains(ev.mousePosition))
            {
                probe=new XY((ev.mousePosition.x-box.x)/box.width,(ev.mousePosition.y-box.y)/box.height);
                ev.Use();
            }
            Pin(left,probe,1,Gold);
            bool inside=Road.Contains(probeBorder,probe);
            var projected=probeWarp.Apply(probe);
            if(inside && projected.OnImage)Pin(right,projected,1,Gold);
            Txt(26,624,675,55,"Click any point on the road in the left frame. The marker on the photo uses the same transformation as the heatmap.",16,Soft);
            Txt(731,624,675,35,!inside?"Outside the road boundary":!projected.OnImage?"Outside this photo":
                "Photo pixel   /   "+Math.Round(projected.x*photo.width)+", "+Math.Round(projected.y*photo.height),18,Gold,true);
            if(demo || builtIn)Txt(731,666,670,29,Credits,14,Soft);
            if(Btn(26,721,235,41,"Back to results",true))Select(Tab.Camera);
            if(!demo && Btn(273,721,215,41,"Adjust alignment"))Select(Tab.Align);
            Txt(509,720,896,43,"The marker is a geometry check. It does not add a person to the count.",15,Soft);
        }
        void RoadEdit()
        {
            var r=Fit(window,aspect);
            Base(r,still,config.road);EditPoints(r,draft,false);
            Txt(1100,150,280,30,"Road boundary",22,Bright,true);
            Txt(1100,192,282,88,"Drag the green square at each corner. Trace the motor lanes along both curbs. Keep cycle paths and sidewalks outside.",16,Soft);
            Txt(1100,278,282,70,"A footpoint touching the boundary counts. One frame is enough.",16,Bright);
            if(Btn(1100,368,280,42,"Draw a new outline")){draft.Clear();drawing=true;drag=-1;}
            if(Btn(1100,420,135,40,"Undo point",false,draft.Count>0))draft.RemoveAt(draft.Count-1);
            if(Btn(1245,420,135,40,"Reset")){draft.Clear();draft.AddRange(demo?config.road:Defaults().road);drawing=false;}
            Txt(1100,480,280,64,drawing?"Click corners in order around the road. The last edge closes automatically.":"The saved outline is shared by all runs of this recording.",15,Soft);
            if(Btn(1100,570,280,45,"Apply road",true,draft.Count>=3))
            {var c=CopySetup();c.road=draft.ToArray();c.roadChecked=true;Apply(c,choices,Tab.Camera);}
            if(Btn(1100,626,280,38,"Cancel"))Select(Tab.Camera);
        }
        void Alignment()
        {
            bool wasMap=onMap;
            Rect r=Fit(window,onMap?mapAspect:aspect);
            Base(r,onMap?overhead:still,null);
            if(!onMap)Outline(r,config.road,new Color(.24f,.96f,.86f,.55f));
            EditPoints(r,onMap?draftMap:draftImage,true);
            Txt(1100,144,280,35,"Perspective match",22,Bright,true);
            Txt(1100,185,285,45,wasMap?"AERIAL PHOTO":"CAMERA FRAME",16,Gold,true);
            Txt(1100,231,283,88,"Use the same paint marks or curb corners on the ground. Spread 4–12 pairs across both sides, near and far.",16,Soft);
            Txt(1100,318,283,49,draftImage.Count>draftMap.Count?"Match point "+draftImage.Count+" on the photo.":draftMap.Count+" pairs   /   drag a point to adjust",15,Bright);
            if(Btn(1100,375,135,38,"Camera",!onMap,draftMap.Count==draftImage.Count)){onMap=false;drag=-1;}
            if(Btn(1245,375,135,38,"Photo",onMap)){onMap=true;drag=-1;}
            if(Btn(1100,424,135,38,"Undo",false,draftImage.Count>0))
            {
                if(draftMap.Count==draftImage.Count)draftMap.RemoveAt(draftMap.Count-1);
                draftImage.RemoveAt(draftImage.Count-1);onMap=false;dirtyPairs=true;
            }
            if(Btn(1245,424,135,38,"New pairs")){draftMap.Clear();draftImage.Clear();onMap=false;dirtyPairs=true;}
            if(Btn(1100,471,280,37,"Restore bridge estimate",false,builtIn))
            {
                var c=Setup.Bridge();draftImage.Clear();draftMap.Clear();draftImage.AddRange(c.image);draftMap.AddRange(c.aerial);
                dirtyPairs=false;onMap=false;restored=true;
            }
            Txt(1100,514,280,59,"Click a point on the frame, then its twin on the photo. Use New pairs to start from zero.",14,Soft);
            if(Btn(1100,582,280,43,"Fit and save",true,draftMap.Count>=4 && draftImage.Count==draftMap.Count))
            {
                var c=CopySetup();c.image=draftImage.ToArray();c.aerial=draftMap.ToArray();
                c.estimated=(config.estimated || restored) && !dirtyPairs;
                Apply(c,choices,Tab.Map);
            }
            if(Btn(1100,637,280,35,"Cancel"))Select(Tab.Map);
            if(builtIn && wasMap)Txt(34,706,910,22,Credits,13,Soft);
        }
        bool restored;
        string TextBox(string value,float y)
        {
            edit.fontSize=Math.Max(11,(int)(16*scale));
            return GUI.TextField(Px(new Rect(1100,y,280,35)),value??"",edit);
        }
        void Review()
        {
            View(false);
            Txt(1100,146,280,36,"ID review",22,Bright,true);
            Txt(1100,186,280,84,"Possible riders were flagged by repeated overlap with a bicycle or motorbike. Review before excluding.",15,Soft);
            string candidates=string.Join(", ",study.riderCandidates);
            if(candidates.Length>90)candidates=candidates.Substring(0,86)+" ...";
            Txt(1100,276,280,65,candidates.Length==0?"No flagged road IDs":candidates,15,Gold);
            if(Btn(1100,351,280,38,review.filterRiders?"Skip flagged riders    ON":"Skip flagged riders    OFF",review.filterRiders,info.riderCheck))
                review.filterRiders=!review.filterRiders;
            Txt(1100,404,280,29,"Always exclude IDs",15,Bright);
            review.remove=TextBox(review.remove,435);
            Txt(1100,478,280,29,"Keep flagged IDs",15,Bright);
            review.keep=TextBox(review.keep,511);
            Txt(1100,550,280,39,"Use commas. Saved for this run only.",14,Soft);
            if(Btn(1100,595,280,41,"Apply review",true))Apply(CopySetup(),review,Tab.Camera);
            if(Btn(1100,645,280,35,"Cancel"))Select(Tab.Camera);
        }
        static string Stamp(int n,float fps)
        {
            double sec=Math.Max(0,n)/(double)fps;
            return ((int)(sec/60)).ToString("00")+":"+((int)sec%60).ToString("00")+"."+(((int)(sec*100))%100).ToString("00");
        }
        void ResultPanel()
        {
            bool map=tab==Tab.Map;
            View(map);
            int current=study.Until(frame);
            Txt(1100,144,280,29,final?"DISTINCT ROAD IDs":"ROAD IDs SO FAR",14,Accent,true);
            Txt(1097,177,280,73,current.ToString("N0"),57,Bright,true);
            Txt(1100,256,280,50,"One count per ID across all visits. First sightings on the road count.",15,Soft);
            Fill(new Rect(1100,325,277,1),Card);
            Txt(1100,339,280,32,final?"Local path density":"Active on the road",19,Bright,true);
            if(final)
            {
                for(int i=0;i<70;i++)Fill(new Rect(1100+4*i,386,4.2f,11),Paint(i/69f));
                Txt(1100,400,280,31,"Less                                           More",14,Soft);
                Txt(1100,432,280,58,"Each ID contributes at most once per spot. Colours scale to this view.",15,Soft);
            }
            else
            {
                int active=0;
                foreach(var path in study.paths)if(path.First<=frame && frame<=path.Last && path.IndexAt(frame)>=0)active++;
                Txt(1100,377,280,53,active.ToString(),34,Gold,true);
                Txt(1100,430,280,58,"Dots mark estimated foot positions. Trails show consecutive observations.",15,Soft);
            }
            Fill(new Rect(1100,498,278,1),Card);
            string note=config.roadChecked?"Road outline saved":"Check the road outline";
            if(map)note=overhead==null?"Schematic view":study.map==null?"No matching points":config.estimated?"Estimated alignment":"Custom alignment";
            Txt(1100,511,282,30,note,16,Gold,true);
            string stats=study.filtered+" IDs excluded   /   "+study.riderCandidates.Count+" flagged";
            if(map && study.map!=null)
            {
                stats=study.map.offImage+" samples outside the map.";
                if(config.estimated)stats+=" Approximate positions only.";
                else if(config.image!=null && config.image.Length>4)
                    stats+=" Fit RMS "+study.transform.rms.ToString("0.0")+" px. Worst pair #"+study.transform.worstIndex+".";
                else stats+=" Four pairs give no independent check.";
            }
            Txt(1100,546,285,58,stats,14,Soft);
            if(Btn(1100,610,280,42,demo?"Export demo":"Export PNG + CSV",true))Export();
            if(registered!=null && registered.Available &&
                Btn(1100,658,280,36,correctionOn?"Wind correction   ON":"Wind correction   OFF",correctionOn))
                ToggleMotion();
        }
        void Transport()
        {
            if(Btn(26,720,128,42,playing?"Pause":final?"Replay":"Play",true))
            {
                if(playing)Pause();
                else Seek(final || frame==lastFrame?info.startFrame:frame,true);
            }
            if(Btn(165,720,125,42,"Final heat",final))Final();
            int f=frame;
            float next=GUI.HorizontalSlider(Px(new Rect(318,735,721,27)),f,info.startFrame,Math.Max(info.startFrame+1,lastFrame));
            int target=Mathf.RoundToInt(next);
            if(target!=f && !pendingSeek)Seek(target,false);
            Txt(1074,719,330,44,Stamp(frame,info.fps)+"  /  "+Stamp(lastFrame,info.fps),18,Bright,true);
        }
        void OnGUI()
        {
            if(label==null)
            {
                label=new GUIStyle(GUI.skin.label) {alignment=TextAnchor.MiddleLeft,wordWrap=true,clipping=TextClipping.Clip,padding=new RectOffset()};
                strong=new GUIStyle(label) {fontStyle=FontStyle.Bold};
                centered=new GUIStyle(strong){alignment=TextAnchor.MiddleCenter};
                edit=new GUIStyle(GUI.skin.textField){alignment=TextAnchor.MiddleLeft};
            }
            scale=Math.Min(Screen.width/1440f,Screen.height/810f);
            if(scale<=0)return;
            ox=(Screen.width-1440*scale)*.5f;oy=(Screen.height-810*scale)*.5f;
            Fill(new Rect(-ox/scale,-oy/scale,Screen.width/scale,Screen.height/scale),Ink);
            Fill(new Rect(26,22,6,40),Accent);
            Txt(46,15,222,51,"ROAD HEAT",25,Bright,true);
            if(Btn(1285,22,121,39,"Reload",false,!loading)){Open();return;}
            if(study==null || loading)
            {
                Txt(100,300,1240,140,loading?"Reading tracks and building the maps…":fault,23,loading?Bright:Error,true,true);
                return;
            }
            Txt(248,19,285,42,demo?(tab==Tab.Check?"C0027   /   PREVIEW":"DEMO   /   SYNTHETIC"):bridge?"C0027   /   TIETGENSGADE":"LOCAL RECORDING",16,demo?Gold:Soft,true);
            if(Btn(535,22,120,39,"Check",tab==Tab.Check,demo || (overhead!=null && study.map!=null)))Select(Tab.Check);
            if(Btn(665,22,118,39,"Camera",tab==Tab.Camera))Select(Tab.Camera);
            if(Btn(793,22,118,39,"Top view",tab==Tab.Map))Select(Tab.Map);
            if(Btn(921,22,107,39,"Road",tab==Tab.Road))Select(Tab.Road);
            if(Btn(1038,22,107,39,"Align",tab==Tab.Align,overhead!=null))Select(Tab.Align);
            if(Btn(1155,22,114,39,"Review",tab==Tab.Review))Select(Tab.Review);
            if(tab==Tab.Check){CheckView();return;}
            string sub=tab==Tab.Road?"EDIT   /   DRIVEABLE AREA":tab==Tab.Align?"CALIBRATION   /   GROUND PLANE":
                       tab==Tab.Review?"REVIEW   /   CURRENT RUN":final?"FINAL   /   ALL ROAD OBSERVATIONS":"REPLAY   /   SOURCE TIME";
            Txt(26,76,650,34,sub,15,Accent,true);
            Txt(680,76,620,34,Stamp(info.startFrame,info.fps)+"  –  "+Stamp(lastFrame,info.fps)+
                "     /     "+info.frames+" frames     /     "+info.fps.ToString("0.##")+" fps     /     "+videoNote,14,Soft);
            Fill(window,Panel);Fill(new Rect(1077,123,329,580),Panel);
            if(tab==Tab.Road)RoadEdit();
            else if(tab==Tab.Align)Alignment();
            else if(tab==Tab.Review)Review();
            else {ResultPanel();Transport();}
            if(tab==Tab.Road || tab==Tab.Align || tab==Tab.Review)
                Txt(26,731,1360,35,"Changes take effect only after Apply or Fit and save. Use the tabs to leave without saving.",15,Soft);
            Txt(26,771,1390,31,string.IsNullOrEmpty(fault)?notice:fault,14,string.IsNullOrEmpty(fault)?Soft:Error);
        }
    }
}
