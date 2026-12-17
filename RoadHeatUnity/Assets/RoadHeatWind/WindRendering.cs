using System;
using System.IO;
using UnityEngine;

using RoadHeat;

namespace RoadHeat.Wind
{
    public partial class WindRoadView
    {
        static readonly Color32[] palette={
            new Color32(31,143,249,255), new Color32(33,226,217,255), new Color32(114,240,133,255),
            new Color32(255,221,69,255),new Color32(255,116,48,255),new Color32(250,42,66,255)};
        static Color32 Paint(float t)
        {
            t=Mathf.Clamp01(t);
            float scaled=t*(palette.Length-1);
            int k=Math.Min(palette.Length-2,(int)scaled);
            return Color32.Lerp(palette[k],palette[k+1],scaled-k);
        }
        static Color32 Heat(float value,float peak)
        {
            if(value<=0 || peak<=0)return new Color32(0,0,0,0);
            Color32 c=Paint((float)Math.Sqrt(value/peak));
            c.a=(byte)(225*Math.Min(1,Math.Sqrt(value*1.6)));
            return c;
        }
        static Texture2D HeatTexture(Field field)
        {
            int w=field.width,h=field.height;
            var texture=new Texture2D(w,h,TextureFormat.RGBA32,false);
            texture.wrapMode=TextureWrapMode.Clamp;
            var px=new Color32[w*h];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                px[(h-y-1)*w+x]=Heat(field.density[y*w+x],field.peak);
            texture.SetPixels32(px);texture.Apply(false,false);
            return texture;
        }
        static void SavePng(string file,int w,int h,Color32[] colors)
        {
            var output=new Texture2D(w,h,TextureFormat.RGBA32,false);
            try
            {
                output.SetPixels32(colors);output.Apply(false,false);
                File.WriteAllBytes(file,ImageConversion.EncodeToPNG(output));
            }
            finally{Destroy(output);}
        }
        void SaveLayer(string dest,string name,Texture2D background,Field field,XY[] polygon,int w,int h)
        {
            var heat=new Color32[w*h];
            var canvas=background==null?new Color32[w*h]:background.GetPixels32();
            for(int y=0;y<h;y++)
            {
                float v=(y+.5f)/h;
                int fy=Math.Min(field.height-1,(int)(v*field.height));
                for(int x=0;x<w;x++)
                {
                    int i=(h-1-y)*w+x;
                    float u=(x+.5f)/w;
                    int fx=Math.Min(field.width-1,(int)(u*field.width));
                    float value=field.density[fy*field.width+fx];
                    if(value==0 && background!=null)continue;
                    bool inside=Road.Contains(polygon,new XY(u,v));
                    if(background==null) canvas[i]=inside?new Color32(49,69,86,255):new Color32(13,25,40,255);
                    if(!inside || value==0)continue;
                    var c=Heat(value,field.peak);
                    heat[i]=c;
                    var blended=Color32.Lerp(canvas[i],c,c.a/255f);
                    blended.a=255;canvas[i]=blended;
                }
            }
            string label=demo?"DEMO  /  SYNTHETIC":name=="map"?(config.estimated?"ESTIMATED":"MANUAL FIT"):
                            name=="scheme"?"SCHEME":"CAMERA";
            if(registered!=null && registered.Available)label+=correctionOn?"  /  WIND ON":"  /  WIND OFF";
            label+="  /  ROAD IDS "+study.paths.Count;
            if(name=="map" && builtIn)label+="  /  ESRI WORLD IMAGERY  /  DENMARK 2012";
            Caption(canvas,w,h,label);
            SavePng(Path.Combine(dest,name+"_heat.png"),w,h,heat);
            SavePng(Path.Combine(dest,name+"_overlay.png"),w,h,canvas);
        }
        // Small portable uppercase credit strip for flattened PNGs. No dependency on OS fonts.
        static readonly string[] glyphs={
            "0e11111f111111","1e11111e11111e","0f10101010100f","1e11111111111e","1f10101e10101f",
            "1f10101e101010","0f10101311110f","1111111f111111","0e04040404040e","0702020212120c",
            "11121418141211","1010101010101f","111b1515111111","11191513111111","0e11111111110e",
            "1e11111e101010","0e11111115120d","1e11111e141211","0f10100e01011e","1f040404040404",
            "1111111111110e","11111111110a04","11111115151b11","11110a040a1111","11110a04040404","1f01020408101f",
            "0e11131519110e","040c040404040e","0e11010204081f","1e01010e01011e","02060a121f0202",
            "1f10101e01011e","0e10101e11110e","1f010204080808","0e11110e11110e","0e11110f01010e","01010204081010"};
        static void Caption(Color32[] canvas,int w,int h,string text)
        {
            int scale=Mathf.Clamp((w-10)/(6*text.Length),1,3);
            int bar=Math.Min(h,scale*13);
            for(int i=0;i<bar*w;i++)canvas[i]=new Color32(12,23,36,255);
            for(int i=0;i<text.Length;i++)
            {
                int gi="ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789/".IndexOf(text[i]);
                if(gi<0)continue;
                for(int r=0;r<7;r++)
                {
                    int bits=Convert.ToInt32(glyphs[gi].Substring(2*r,2),16);
                    for(int x=0;x<5;x++)if((bits & (1<<(4-x)))!=0)
                    for(int a=0;a<scale;a++)for(int b=0;b<scale;b++)
                    {
                        int u=5+(i*6+x)*scale+a,v=(9-r)*scale+b;
                        if(u<w && v<h)canvas[v*w+u]=new Color32(232,246,254,255);
                    }
                }
            }
        }
    }
}
