using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class CustomSkinShow {
    internal string Id { get; set; }
    internal string Name { get; set; }
    internal string FilePath { get; set; }
    internal int Frames { get; set; }
    internal int Fps { get; set; }
    internal double Scale { get; set; }
    internal double HitboxInset { get; set; }
}

internal sealed class CustomSkinInfo {
    internal const string IdPrefix="custom:";
    internal string Id { get; set; }
    internal string Key { get { return IdPrefix+(Id??""); } }
    internal string Name { get; set; }
    internal string FolderPath { get; set; }
    internal string IdlePath { get; set; }
    internal string PressedPath { get; set; }
    internal string LowPath { get; set; }
    internal string WorkingPath { get; set; }
    internal List<CustomSkinShow> Shows { get; set; }
    internal string ModelMatch { get; set; }
    internal int IdleFrames { get; set; }
    internal int LowFrames { get; set; }
    internal int WorkingFrames { get; set; }
    internal int Fps { get; set; }
    internal int WorkingFps { get; set; }
    internal bool Patrol { get; set; }
    internal double PatrolSpeed { get; set; }
    internal bool FacesLeft { get; set; }
    internal bool IsBundled { get; set; }
    internal bool IsAnimated { get { return IdleFrames>1 || LowFrames>1 || WorkingFrames>1 || (Shows!=null && Shows.Count>0); } }
    internal int SourceWidth { get; set; }
    internal int SourceHeight { get; set; }
    internal int CroppedWidth { get; set; }
    internal int CroppedHeight { get; set; }
}

internal static class CustomSkins {
    const int MaxSourceBytes=20*1024*1024;
    const int MaxSourceDimension=16384;
    const long MaxSourcePixels=64L*1024*1024;
    const int MaxStoredDimension=512;
    static readonly Regex SafeIdPattern=new Regex(@"^[a-zA-Z0-9_-]{1,48}\z",RegexOptions.CultureInvariant);
    internal static readonly string DefaultFolder=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QuotaBuddy","skins");

    static readonly HashSet<string> ReservedDeviceNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "CON","PRN","AUX","NUL",
        "COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9",
        "LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9"
    };

    internal static bool IsSafeSkinId(string id){
        if(string.IsNullOrWhiteSpace(id) || id.Length>48)return false;
        if(id!=id.Trim(' ','.'))return false;
        if(id=="." || id==".." || id.Contains(".."))return false;
        foreach(char ch in id){
            if(ch=='/' || ch=='\\' || ch==':' || ch=='*' || ch=='?' || ch=='"' || ch=='<' || ch=='>' || ch=='|' || ch<0x20)
                return false;
        }
        string stem=id;
        int dot=stem.IndexOf('.');
        if(dot>=0)stem=stem.Substring(0,dot);
        if(ReservedDeviceNames.Contains(stem))return false;
        return true;
    }

    static BitmapSource DecodeBitmap(string path,int maxDecodeSide,out int origW,out int origH){
        origW=0;origH=0;
        if(string.IsNullOrWhiteSpace(path) || !File.Exists(path))return null;
        try{
            var info=new FileInfo(path);
            if(info.Length<=0 || info.Length>MaxSourceBytes)return null;
            using(var fs=File.OpenRead(path)){
                var probe=BitmapDecoder.Create(fs,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
                if(probe.Frames==null || probe.Frames.Count==0)return null;
                origW=probe.Frames[0].PixelWidth;
                origH=probe.Frames[0].PixelHeight;
                if(origW<=0 || origH<=0 || origW>MaxSourceDimension || origH>MaxSourceDimension || (long)origW*origH>MaxSourcePixels)return null;
                int maxSide=Math.Max(origW,origH);
                fs.Position=0;
                if(maxDecodeSide>0 && maxSide>maxDecodeSide){
                    var img=new BitmapImage();
                    img.BeginInit();
                    img.CacheOption=BitmapCacheOption.OnLoad;
                    img.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
                    if(origW>=origH)img.DecodePixelWidth=maxDecodeSide;
                    else img.DecodePixelHeight=maxDecodeSide;
                    img.StreamSource=fs;
                    img.EndInit();
                    img.Freeze();
                    return img;
                }
                var dec=BitmapDecoder.Create(fs,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
                if(dec.Frames==null || dec.Frames.Count==0)return null;
                var frame=dec.Frames[0];
                if(frame.CanFreeze && !frame.IsFrozen)frame.Freeze();
                return frame;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(FormatException){}catch(NotSupportedException){}catch(OverflowException){}catch(ArgumentException){}
        return null;
    }

    static BitmapSource DecodeBitmap(string path,int maxDecodeSide){
        int w,h;
        return DecodeBitmap(path,maxDecodeSide,out w,out h);
    }

    static BitmapSource DownscaleIfNeeded(BitmapSource src,int maxDim){
        if(src==null)return null;
        int maxSide=Math.Max(src.PixelWidth,src.PixelHeight);
        if(maxSide<=maxDim)return src;
        double scale=(double)maxDim/maxSide;
        var scaled=new TransformedBitmap(src,new ScaleTransform(scale,scale));
        scaled.Freeze();
        return scaled;
    }

    internal static Int32Rect FindAlphaBounds(BitmapSource source){
        if(source==null || source.PixelWidth<=0 || source.PixelHeight<=0)return Int32Rect.Empty;
        int w=source.PixelWidth,h=source.PixelHeight;
        BitmapSource bgra=source.Format==PixelFormats.Bgra32
            ?source
            :new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
        int stride=w*4;
        byte[] pixels=new byte[stride*h];
        bgra.CopyPixels(pixels,stride,0);
        int minX=w,minY=h,maxX=-1,maxY=-1;
        for(int y=0;y<h;y++){
            int row=y*stride;
            for(int x=0;x<w;x++){
                if(pixels[row+x*4+3]>16){
                    if(x<minX)minX=x;
                    if(x>maxX)maxX=x;
                    if(y<minY)minY=y;
                    if(y>maxY)maxY=y;
                }
            }
        }
        if(maxX<minX || maxY<minY)return new Int32Rect(0,0,w,h);
        return new Int32Rect(minX,minY,maxX-minX+1,maxY-minY+1);
    }

    static BitmapSource CropExact(BitmapSource source,Int32Rect rect){
        if(source==null)return null;
        BitmapSource bgra=source.Format==PixelFormats.Bgra32
            ?source
            :new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
        if(rect.IsEmpty || (rect.X==0 && rect.Y==0 && rect.Width==bgra.PixelWidth && rect.Height==bgra.PixelHeight)){
            if(bgra.CanFreeze && !bgra.IsFrozen)bgra.Freeze();
            return bgra;
        }
        var cropped=new CroppedBitmap(bgra,rect);
        cropped.Freeze();
        return cropped;
    }

    static Int32Rect UnionRect(Int32Rect a,Int32Rect b){
        if(a.IsEmpty)return b;
        if(b.IsEmpty)return a;
        int x0=Math.Min(a.X,b.X);
        int y0=Math.Min(a.Y,b.Y);
        int x1=Math.Max(a.X+a.Width,b.X+b.Width);
        int y1=Math.Max(a.Y+a.Height,b.Y+b.Height);
        return new Int32Rect(x0,y0,x1-x0,y1-y0);
    }

    internal static BitmapSource AutoCropAlpha(BitmapSource source,out Int32Rect cropRect){
        cropRect=FindAlphaBounds(source);
        if(cropRect.IsEmpty)return null;
        return CropExact(source,cropRect);
    }

    internal static BitmapSource LoadAndAutoCrop(string path,out int srcW,out int srcH,out Int32Rect cropRect){
        srcW=0;srcH=0;cropRect=Int32Rect.Empty;
        var bounded=DecodeBitmap(path,MaxStoredDimension*2,out srcW,out srcH);
        if(bounded==null || bounded.PixelWidth<=0 || bounded.PixelHeight<=0)return null;
        return AutoCropAlpha(bounded,out cropRect);
    }

    // Loads idle and optional pressed frames together; when both share the same canvas size,
    // crops both with their union Alpha bounding box so pressing never shifts or scales the sprite.
    internal static bool LoadPairAligned(string idlePath,string pressedPath,out BitmapSource idleOut,out BitmapSource pressedOut,out int srcW,out int srcH,out Int32Rect cropOut){
        idleOut=null;pressedOut=null;srcW=0;srcH=0;cropOut=Int32Rect.Empty;
        var boundedIdle=DecodeBitmap(idlePath,MaxStoredDimension*2,out srcW,out srcH);
        if(boundedIdle==null || boundedIdle.PixelWidth<=0 || boundedIdle.PixelHeight<=0)return false;
        var idleRect=FindAlphaBounds(boundedIdle);

        int pw,ph;
        BitmapSource boundedPressed=string.IsNullOrWhiteSpace(pressedPath)?null:DecodeBitmap(pressedPath,MaxStoredDimension*2,out pw,out ph);
        if(boundedPressed!=null && boundedPressed.PixelWidth>0 && boundedPressed.PixelHeight>0){
            var pressedRect=FindAlphaBounds(boundedPressed);
            if(boundedIdle.PixelWidth==boundedPressed.PixelWidth && boundedIdle.PixelHeight==boundedPressed.PixelHeight){
                var shared=UnionRect(idleRect,pressedRect);
                idleOut=DownscaleIfNeeded(CropExact(boundedIdle,shared),MaxStoredDimension);
                pressedOut=DownscaleIfNeeded(CropExact(boundedPressed,shared),MaxStoredDimension);
                cropOut=shared;
                return idleOut!=null;
            }
            pressedOut=DownscaleIfNeeded(CropExact(boundedPressed,pressedRect),MaxStoredDimension);
        }
        idleOut=DownscaleIfNeeded(CropExact(boundedIdle,idleRect),MaxStoredDimension);
        cropOut=idleRect;
        return idleOut!=null;
    }

    static BitmapSource MaterializeBitmap(BitmapSource src){
        if(src==null || src.PixelWidth<=0 || src.PixelHeight<=0)return null;
        BitmapSource bgra=src.Format==PixelFormats.Bgra32
            ?src
            :new FormatConvertedBitmap(src,PixelFormats.Bgra32,null,0);
        int w=bgra.PixelWidth,h=bgra.PixelHeight,stride=w*4;
        byte[] pixels=new byte[stride*h];
        bgra.CopyPixels(pixels,stride,0);
        var flat=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,stride);
        flat.Freeze();
        return flat;
    }

    internal static ImageSource[] LoadSpriteFrames(string path,int frameCount){
        if(string.IsNullOrWhiteSpace(path) || !File.Exists(path))return null;
        int count=Math.Max(1,Math.Min(64,frameCount));
        int maxSide=count>1?MaxSourceDimension:MaxStoredDimension*2;
        var sheet=DecodeBitmap(path,maxSide);
        if(sheet==null || sheet.PixelWidth<=0 || sheet.PixelHeight<=0)return null;
        if(count<=1){
            Int32Rect crop;
            var single=MaterializeBitmap(DownscaleIfNeeded(AutoCropAlpha(sheet,out crop),MaxStoredDimension));
            return single==null?null:new ImageSource[]{single};
        }
        int cellW=sheet.PixelWidth/count;
        int cellH=sheet.PixelHeight;
        if(cellW<=0 || cellH<=0)return null;
        BitmapSource bgra=sheet.Format==PixelFormats.Bgra32
            ?sheet
            :new FormatConvertedBitmap(sheet,PixelFormats.Bgra32,null,0);
        var frames=new ImageSource[count];
        for(int i=0;i<count;i++){
            var cell=new CroppedBitmap(bgra,new Int32Rect(i*cellW,0,cellW,cellH));
            var sized=DownscaleIfNeeded(cell,MaxStoredDimension);
            frames[i]=MaterializeBitmap(sized);
        }
        return frames;
    }

    static void SavePng(BitmapSource bmp,string path){
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var fs=File.Create(path))enc.Save(fs);
    }

    static string SafeChildPath(string dir,string relativeName){
        if(string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(relativeName))return null;
        try{
            if(Path.IsPathRooted(relativeName) || relativeName.Contains(":"))return null;
            string root=Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            string full=Path.GetFullPath(Path.Combine(root,relativeName));
            if(full.StartsWith(root,StringComparison.OrdinalIgnoreCase) && File.Exists(full))return full;
        }catch(ArgumentException){}catch(IOException){}catch(NotSupportedException){}
        return null;
    }

    static string SanitizeId(string name){
        var sb=new StringBuilder();
        if(!string.IsNullOrWhiteSpace(name)){
            foreach(char ch in name.Trim()){
                if((ch>='a' && ch<='z') || (ch>='A' && ch<='Z') || (ch>='0' && ch<='9') || ch=='_' || ch=='-')
                    sb.Append(char.ToLowerInvariant(ch));
                else if(ch==' ' && sb.Length>0 && sb[sb.Length-1]!='-')
                    sb.Append('-');
                if(sb.Length>=24)break;
            }
        }
        string stem=sb.ToString().Trim('-');
        if(stem.Length==0)stem="skin";
        return stem+"-"+Guid.NewGuid().ToString("N").Substring(0,6);
    }

    internal static List<CustomSkinInfo> LoadAll(string rootDir){
        var result=new List<CustomSkinInfo>();
        if(string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))return result;
        string rootFull;
        try{rootFull=Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;}
        catch(Exception){return result;}
        var json=new JavaScriptSerializer();
        try{
            foreach(string sub in Directory.EnumerateDirectories(rootFull)){
                string id=Path.GetFileName(sub);
                if(!IsSafeSkinId(id))continue;
                var info=ReadPack(sub,id,json);
                if(info!=null)result.Add(info);
            }
            // Allow dropping loose PNGs (including Chinese/Unicode filenames) directly into skins\.
            foreach(string png in Directory.EnumerateFiles(rootFull,"*.png")){
                string stem=Path.GetFileNameWithoutExtension(png);
                if(string.IsNullOrWhiteSpace(stem) ||
                   stem.EndsWith(".pressed",StringComparison.OrdinalIgnoreCase) ||
                   stem.EndsWith(".low",StringComparison.OrdinalIgnoreCase) ||
                   stem.EndsWith(".working",StringComparison.OrdinalIgnoreCase) ||
                   stem.EndsWith(".doze",StringComparison.OrdinalIgnoreCase) ||
                   stem.EndsWith(".blink",StringComparison.OrdinalIgnoreCase) ||
                   stem.EndsWith(".crawler",StringComparison.OrdinalIgnoreCase))continue;
                if(!IsSafeSkinId(stem))continue;
                if(result.Exists(s=>string.Equals(s.Id,stem,StringComparison.OrdinalIgnoreCase)))continue;
                string pressed=Path.Combine(rootFull,stem+".pressed.png");
                result.Add(new CustomSkinInfo{
                    Id=stem,
                    Name=stem.Length>32?stem.Substring(0,32):stem,
                    FolderPath=rootFull,
                    IdlePath=png,
                    PressedPath=File.Exists(pressed)?pressed:null,
                    ModelMatch=""
                });
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        result.Sort((a,b)=>StringComparer.OrdinalIgnoreCase.Compare(a.Name,b.Name));
        return result;
    }

    static CustomSkinInfo ReadPack(string dir,string id,JavaScriptSerializer json){
        string manifest=Path.Combine(dir,"skin.json");
        string name=id;
        string idleRel="idle.png";
        string pressedRel="pressed.png";
        string lowRel="low.png";
        string workingRel="working.png";
        string match="";
        int idleFrames=1,lowFrames=1,workingFrames=1,fps=12,workingFps=0;
        bool patrol=false,facesLeft=false;
        double patrolSpeed=65.0;
        var shows=new List<CustomSkinShow>();
        if(File.Exists(manifest)){
            try{
                if(new FileInfo(manifest).Length<=256*1024){
                var obj=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(manifest,Encoding.UTF8));
                if(obj!=null){
                    string n=ReadStr(obj,"name");if(!string.IsNullOrWhiteSpace(n))name=n.Trim();
                    string i=ReadStr(obj,"idle");if(!string.IsNullOrWhiteSpace(i))idleRel=i.Trim();
                    string p=ReadStr(obj,"pressed");if(!string.IsNullOrWhiteSpace(p))pressedRel=p.Trim();
                    string l=ReadStr(obj,"low");if(!string.IsNullOrWhiteSpace(l))lowRel=l.Trim();
                    string w=ReadStr(obj,"working");if(!string.IsNullOrWhiteSpace(w))workingRel=w.Trim();
                    string m=ReadStr(obj,"modelMatch");if(m!=null)match=m.Trim();
                    idleFrames=Math.Max(1,Math.Min(64,ReadInt(obj,"frames",ReadInt(obj,"idleFrames",1))));
                    lowFrames=Math.Max(1,Math.Min(64,ReadInt(obj,"lowFrames",1)));
                    workingFrames=Math.Max(1,Math.Min(64,ReadInt(obj,"workingFrames",1)));
                    fps=Math.Max(1,Math.Min(60,ReadInt(obj,"fps",12)));
                    int wf=ReadInt(obj,"workingFps",0);
                    workingFps=wf>0?Math.Max(1,Math.Min(60,wf)):0;
                    patrol=ReadBool(obj,"patrol",false);
                    facesLeft=ReadBool(obj,"facesLeft",false);
                    patrolSpeed=Math.Max(15.0,Math.Min(240.0,ReadDouble(obj,"patrolSpeed",65.0)));
                    var rawShows=ReadObj(obj,"shows") as System.Collections.IEnumerable;
                    if(rawShows!=null && !(rawShows is string)){
                        int idx=0;
                        var seenShowIds=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach(var item in rawShows){
                            var sd=item as Dictionary<string,object>;
                            if(sd==null)continue;
                            string sf=ReadStr(sd,"file");
                            string sPath=SafeChildPath(dir,sf);
                            if(sPath==null)continue;
                            string sid=ReadStr(sd,"id");
                            sid=string.IsNullOrWhiteSpace(sid)?"show-"+(++idx):sid.Trim();
                            if(!seenShowIds.Add(sid))continue;
                            string sname=ReadStr(sd,"name");
                            if(string.IsNullOrWhiteSpace(sname))sname=sid;
                            sname=sname.Trim();
                            if(sname.Length>24)sname=sname.Substring(0,24);
                            int sframes=Math.Max(1,Math.Min(64,ReadInt(sd,"frames",1)));
                            int sfps=Math.Max(1,Math.Min(60,ReadInt(sd,"fps",fps)));
                            double sscale=Math.Max(0.5,Math.Min(2.5,ReadDouble(sd,"scale",1.0)));
                            double sinset=Math.Max(0.0,Math.Min(0.35,ReadDouble(sd,"hitboxInset",0.0)));
                            shows.Add(new CustomSkinShow{Id=sid,Name=sname,FilePath=sPath,Frames=sframes,Fps=sfps,Scale=sscale,HitboxInset=sinset});
                            if(shows.Count>=12)break;
                        }
                    }
                }
                }
            }catch(Exception){}
        }
        string idlePath=SafeChildPath(dir,idleRel);
        if(idlePath==null){
            try{
                foreach(string file in Directory.EnumerateFiles(dir,"*.png")){
                    string fn=Path.GetFileName(file);
                    if(!fn.EndsWith(".pressed.png",StringComparison.OrdinalIgnoreCase) &&
                       !fn.EndsWith(".low.png",StringComparison.OrdinalIgnoreCase) &&
                       !fn.EndsWith(".working.png",StringComparison.OrdinalIgnoreCase) &&
                       !fn.StartsWith("show_",StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(fn,"pressed.png",StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(fn,"low.png",StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(fn,"working.png",StringComparison.OrdinalIgnoreCase)){idlePath=file;break;}
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        if(idlePath==null)return null;
        string pressedPath=SafeChildPath(dir,pressedRel);
        if(pressedPath==null){
            string sib=Path.ChangeExtension(idlePath,".pressed.png");
            if(File.Exists(sib))pressedPath=sib;
        }
        string lowPath=SafeChildPath(dir,lowRel);
        if(lowPath==null){
            string sibLow=Path.ChangeExtension(idlePath,".low.png");
            if(File.Exists(sibLow))lowPath=sibLow;
        }
        string workingPath=SafeChildPath(dir,workingRel);
        if(workingPath==null){
            string sibWork=Path.ChangeExtension(idlePath,".working.png");
            if(File.Exists(sibWork))workingPath=sibWork;
        }
        return new CustomSkinInfo{
            Id=id,
            Name=name.Length>32?name.Substring(0,32):name,
            FolderPath=dir,
            IdlePath=idlePath,
            PressedPath=pressedPath,
            LowPath=lowPath,
            WorkingPath=workingPath,
            Shows=shows,
            ModelMatch=match,
            IdleFrames=idleFrames,
            LowFrames=lowFrames,
            WorkingFrames=workingFrames,
            Fps=fps,
            WorkingFps=workingFps,
            Patrol=patrol,
            PatrolSpeed=patrolSpeed,
            FacesLeft=facesLeft
        };
    }

    static object ReadObj(Dictionary<string,object> dict,string key){
        foreach(var kv in dict)
            if(string.Equals(kv.Key,key,StringComparison.OrdinalIgnoreCase))return kv.Value;
        return null;
    }

    static string ReadStr(Dictionary<string,object> dict,string key){
        return ReadObj(dict,key) as string;
    }

    static int ReadInt(Dictionary<string,object> dict,string key,int fallback){
        object v=ReadObj(dict,key);
        if(v==null)return fallback;
        try{return Convert.ToInt32(v,System.Globalization.CultureInfo.InvariantCulture);}catch(Exception){return fallback;}
    }

    static double ReadDouble(Dictionary<string,object> dict,string key,double fallback){
        object v=ReadObj(dict,key);
        if(v==null)return fallback;
        try{
            double val=Convert.ToDouble(v,System.Globalization.CultureInfo.InvariantCulture);
            return (double.IsNaN(val) || double.IsInfinity(val))?fallback:val;
        }catch(Exception){return fallback;}
    }

    static bool ReadBool(Dictionary<string,object> dict,string key,bool fallback){
        object v=ReadObj(dict,key);
        if(v is bool)return (bool)v;
        if(v is string){
            string s=((string)v).Trim();
            if(s=="1" || s.Equals("true",StringComparison.OrdinalIgnoreCase))return true;
            if(s=="0" || s.Equals("false",StringComparison.OrdinalIgnoreCase))return false;
        }
        return fallback;
    }

    internal static CustomSkinInfo ImportPng(string rootDir,string displayName,string idleSourcePath,string pressedSourcePath,string modelMatch,out string error){
        error=null;
        if(string.IsNullOrWhiteSpace(rootDir)){error="皮肤目录不可用。";return null;}
        if(string.IsNullOrWhiteSpace(idleSourcePath) || !File.Exists(idleSourcePath)){error="请选择有效的待机 PNG 图片。";return null;}
        BitmapSource croppedIdle,croppedPressed;
        int sw,sh;Int32Rect crop;
        if(!LoadPairAligned(idleSourcePath,pressedSourcePath,out croppedIdle,out croppedPressed,out sw,out sh,out crop)){
            error="无法解析该图片（请确认是 20MB 以内的有效透明 PNG/图片）。";
            return null;
        }
        string name=string.IsNullOrWhiteSpace(displayName)?Path.GetFileNameWithoutExtension(idleSourcePath):displayName.Trim();
        if(string.IsNullOrWhiteSpace(name))name="自定义猫猫";
        if(name.Length>32)name=name.Substring(0,32);
        string id=SanitizeId(name);
        if(!SafeIdPattern.IsMatch(id))id="skin-"+Guid.NewGuid().ToString("N").Substring(0,6);
        string packDir=Path.Combine(rootDir,id);
        try{
            Directory.CreateDirectory(packDir);
            string dstIdle=Path.Combine(packDir,"idle.png");
            SavePng(croppedIdle,dstIdle);
            string dstPressed=null;
            if(croppedPressed!=null){
                dstPressed=Path.Combine(packDir,"pressed.png");
                SavePng(croppedPressed,dstPressed);
            }
            var manifest=new Dictionary<string,object>{
                {"name",name},
                {"idle","idle.png"},
                {"pressed",dstPressed!=null?"pressed.png":""},
                {"autoAlphaClip",true},
                {"modelMatch",modelMatch??""}
            };
            string jsonText=new JavaScriptSerializer().Serialize(manifest);
            File.WriteAllText(Path.Combine(packDir,"skin.json"),jsonText,new UTF8Encoding(false));
            return new CustomSkinInfo{
                Id=id,Name=name,FolderPath=packDir,IdlePath=dstIdle,PressedPath=dstPressed,
                ModelMatch=modelMatch??"",SourceWidth=sw,SourceHeight=sh,
                CroppedWidth=croppedIdle.PixelWidth,CroppedHeight=croppedIdle.PixelHeight
            };
        }catch(Exception ex){
            try{if(Directory.Exists(packDir))Directory.Delete(packDir,true);}catch(Exception){}
            error="导入皮肤失败："+ex.Message;
            return null;
        }
    }

    internal static bool Remove(string rootDir,string id){
        if(string.IsNullOrWhiteSpace(rootDir) || !IsSafeSkinId(id))return false;
        try{
            string rootFull=Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            string dir=Path.GetFullPath(Path.Combine(rootFull,id));
            if(dir.Length>rootFull.Length && dir.StartsWith(rootFull,StringComparison.OrdinalIgnoreCase) && Directory.Exists(dir)){
                Directory.Delete(dir,true);
                return true;
            }
            string loose=Path.GetFullPath(Path.Combine(rootFull,id+".png"));
            if(loose.Length>rootFull.Length && loose.StartsWith(rootFull,StringComparison.OrdinalIgnoreCase) && File.Exists(loose)){
                File.Delete(loose);
                string loosePressed=Path.GetFullPath(Path.Combine(rootFull,id+".pressed.png"));
                if(loosePressed.Length>rootFull.Length && loosePressed.StartsWith(rootFull,StringComparison.OrdinalIgnoreCase) && File.Exists(loosePressed))
                    File.Delete(loosePressed);
                return true;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}
        return false;
    }

    internal static ImageSource BuildThumbnailFromPath(string imagePath,int frameCount=1){
        int count=Math.Max(1,Math.Min(64,frameCount));
        int maxSide=count>1?Math.Min(1024,96*count):96;
        var small=DecodeBitmap(imagePath,maxSide);
        if(small==null)return null;
        BitmapSource target=small;
        if(count>1){
            int cw=small.PixelWidth/count;
            if(cw>0)target=CropExact(small,new Int32Rect(0,0,cw,small.PixelHeight));
        }
        Int32Rect crop;
        var cropped=AutoCropAlpha(target,out crop);
        return BuildThumbnail(cropped);
    }

    internal static ImageSource BuildThumbnail(BitmapSource cropped){
        if(cropped==null)return null;
        const double size=18;
        const double r=8.2;
        double c=size/2.0;
        var visual=new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
        using(var dc=visual.RenderOpen()){
            dc.PushClip(new RectangleGeometry(new Rect(0,0,size,size)));
            var bg=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#EAF2FF"));bg.Freeze();
            dc.DrawEllipse(bg,null,new Point(c,c),r,r);
            dc.PushClip(new EllipseGeometry(new Point(c,c),r-0.4,r-0.4));
            double scale=Math.Max((r*2.0)/Math.Max(1,cropped.PixelWidth),(r*2.0)/Math.Max(1,cropped.PixelHeight));
            double dw=cropped.PixelWidth*scale,dh=cropped.PixelHeight*scale;
            dc.DrawImage(cropped,new Rect(c-dw/2.0,c-dh/2.0,dw,dh));
            dc.Pop();
            var ring=new Pen(new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7AA7FF")),1.3);ring.Freeze();
            dc.DrawEllipse(null,ring,new Point(c,c),r,r);
            dc.Pop();
        }
        var rtb=new RenderTargetBitmap(36,36,192,192,PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }
}
