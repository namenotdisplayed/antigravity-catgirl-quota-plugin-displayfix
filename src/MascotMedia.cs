using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class MascotMedia {
    static readonly System.Text.RegularExpressions.Regex EffortSuffix=new System.Text.RegularExpressions.Regex(
        "^(Low|Medium|High|XHigh|Minimal|Max)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    public sealed class Profile {
        public string Image {get;set;}
        public string ClickSound {get;set;}
        public string PressSound {get;set;}
        public string TapSound {get;set;}
    }
    public sealed class Catalog {
        public Profile Default {get;set;}
        public Dictionary<string,Profile> Models {get;set;}
    }

    readonly Image portrait;
    readonly string folder;
    readonly Dictionary<string,Profile> models;
    readonly ImageSource defaultImage,defaultPressedImage;
    readonly string defaultImageName;
    ImageSource defaultLowImage,defaultDozeImage,defaultBlinkImage;
    bool defaultLowLoaded,defaultDozeLoaded,defaultBlinkLoaded;
    ImageSource idleImage,pressedImage,lowImage,dozeImage,blinkImage,quoteExpressionImage;
    bool lowLoaded,dozeLoaded,blinkLoaded;
    string currentSkinImageName,quoteExpressionSuffix;
    bool isPressed,isLowWeekly,isBlinking,isDozing,isWorking;
    internal bool IsLowWeekly {get{return isLowWeekly;}}
    internal bool IsDozing {get{return isDozing;}}
    internal bool IsBlinking {get{return isBlinking;}}
    internal bool IsWorking {get{return isWorking;}}
    internal bool IsClaudeSkin {get{return selectedCustomKey==null && string.Equals(currentSkinImageName,"claude.png",StringComparison.OrdinalIgnoreCase);}}
    readonly Stretch defaultStretch;
    readonly string defaultSound,defaultPressSound;
    readonly Dictionary<string,ImageSource> images=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
    readonly Queue<string> imageOrder=new Queue<string>();
    readonly Dictionary<string,CustomSkinInfo> customSkins=new Dictionary<string,CustomSkinInfo>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ImageSource> customIdleCache=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ImageSource> customPressedCache=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
    static readonly List<CustomSkinShow> EmptyShows=new List<CustomSkinShow>();
    readonly Dictionary<string,ImageSource[]> customIdleFramesCache=new Dictionary<string,ImageSource[]>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ImageSource[]> customLowFramesCache=new Dictionary<string,ImageSource[]>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ImageSource[]> customWorkingFramesCache=new Dictionary<string,ImageSource[]>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ImageSource[]> builtInCrawlerFramesCache=new Dictionary<string,ImageSource[]>(StringComparer.OrdinalIgnoreCase);
    string customSkinsDir;
    string selectedCustomKey;
    CustomSkinInfo activeCustomSkin;
    bool crawlerMode,activeBuiltInCrawler,forcePortraitRefresh;
    string activeBuiltInCrawlerFile;
    ImageSource[] activeIdleFrames,activeLowFrames,activeWorkingFrames,activeShowFrames;
    CustomSkinShow activeShow;
    string activeShowId;
    int animFrameIndex;
    Profile selected;
    Profile selectedPortrait;
    internal bool IsCrawlerMode {get{return crawlerMode;}}
    internal bool IsPatrolSkin {get{return (activeCustomSkin!=null && activeCustomSkin.Patrol) || activeBuiltInCrawler;}}
    internal bool PatrolFacesLeft {get{return activeCustomSkin!=null?activeCustomSkin.FacesLeft:activeBuiltInCrawler;}}
    internal double PatrolBaseSpeed {get{return activeCustomSkin!=null && activeCustomSkin.PatrolSpeed>0?activeCustomSkin.PatrolSpeed:65.0;}}
    internal bool HasWorkingSprite {get{return activeWorkingFrames!=null && activeWorkingFrames.Length>0;}}
    internal List<CustomSkinShow> ActiveSkinShows {get{return activeCustomSkin!=null && activeCustomSkin.Shows!=null?activeCustomSkin.Shows:EmptyShows;}}
    internal string ActiveShowId {get{return activeShowId;}}
    internal bool IsPlayingShow {get{return activeShowFrames!=null && activeShowFrames.Length>0;}}
    internal double ActiveShowScale {get{return IsPlayingShow && activeShow!=null && activeShow.Scale>0?activeShow.Scale:1.0;}}
    internal double ActiveShowHitboxInset {get{return IsPlayingShow && activeShow!=null && activeShow.HitboxInset>0?activeShow.HitboxInset:0.0;}}
    internal double ActiveShowAspect {
        get{
            if(!IsPlayingShow || activeShowFrames==null || activeShowFrames.Length==0)return 0;
            var bmp=activeShowFrames[0] as BitmapSource;
            if(bmp!=null && bmp.PixelWidth>0 && bmp.PixelHeight>0)return (double)bmp.PixelWidth/bmp.PixelHeight;
            var src=activeShowFrames[0];
            return (src!=null && src.Width>0 && src.Height>0)?(src.Width/src.Height):0;
        }
    }
    internal int SpriteAnimationFps {
        get{
            if(activeShow!=null && activeShowFrames!=null && activeShowFrames.Length>1)
                return Math.Max(1,activeShow.Fps);
            if(isWorking && activeWorkingFrames!=null && activeWorkingFrames.Length>1 && activeCustomSkin!=null && activeCustomSkin.WorkingFps>0)
                return activeCustomSkin.WorkingFps;
            if(activeCustomSkin!=null && activeCustomSkin.IsAnimated){
                var cur=CurrentAnimFrames();
                if(cur!=null && cur.Length>1)return Math.Max(1,activeCustomSkin.Fps);
            }
            if(activeBuiltInCrawler)return 12;
            return 0;
        }
    }
    internal bool HasSpriteAnimation {
        get{
            var frames=CurrentAnimFrames();
            return frames!=null && frames.Length>1;
        }
    }
    internal string CustomSkinsDir {get{return customSkinsDir;}}
    internal List<CustomSkinInfo> CustomSkinList {
        get{
            var list=new List<CustomSkinInfo>(customSkins.Values);
            list.Sort((a,b)=>StringComparer.OrdinalIgnoreCase.Compare(a.Name,b.Name));
            return list;
        }
    }
    internal string ClickSoundPath {get;private set;}
    internal string DefaultTapSound {get;private set;}
    internal string TapSoundPath {get;private set;}
    internal string DefaultClickSound {get{return defaultSound;}}
    internal string DefaultPressSound {get{return defaultPressSound;}}
    internal string PressSoundPath {get;private set;}

    internal MascotMedia(string assets,Image portrait){
        folder=Path.GetFullPath(assets).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        this.portrait=portrait;
        var catalog=ReadCatalog(Path.Combine(folder,"mascots.json"));
        var fallback=catalog.Default??new Profile();
        models=new Dictionary<string,Profile>(StringComparer.OrdinalIgnoreCase);
        if(catalog.Models!=null)foreach(var pair in catalog.Models)models[pair.Key]=pair.Value;
        string imageName=fallback.Image;
        var custom=ReadImage(imageName);
        if(custom==null){imageName="mascot.png";custom=ReadImage(imageName);}
        defaultImage=custom??portrait.Source;
        defaultImageName=custom==null?"character-sheet.png":imageName;
        defaultPressedImage=ReadVariantImage(defaultImageName,".pressed.png",defaultImage);
        idleImage=defaultImage;pressedImage=defaultPressedImage;
        currentSkinImageName=defaultImageName;
        defaultStretch=custom==null?portrait.Stretch:Stretch.Uniform;
        defaultSound=AssetPath(fallback.ClickSound,".wav");
        PressSoundPath=defaultPressSound=AssetPath(fallback.PressSound,".wav");
        TapSoundPath=DefaultTapSound=AssetPath(fallback.TapSound,".wav");
        portrait.Source=defaultImage;portrait.Stretch=defaultStretch;ClickSoundPath=defaultSound;
    }
    static Catalog ReadCatalog(string path){
        try{
            var root=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(path));
            var catalog=new Catalog{Models=new Dictionary<string,Profile>()};
            if(root==null)return catalog;
            catalog.Default=ReadProfile(Field(root,"default"));
            var entries=Field(root,"models") as Dictionary<string,object>;
            if(entries!=null)foreach(var entry in entries)catalog.Models[entry.Key]=ReadProfile(entry.Value);
            return catalog;
        }
        catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
        return new Catalog();
    }
    static object Field(Dictionary<string,object> fields,string name){
        object exact;
        if(fields.TryGetValue(name,out exact))return exact;
        foreach(var field in fields)
            if(string.Equals(field.Key,name,StringComparison.OrdinalIgnoreCase))return field.Value;
        return null;
    }
    static Profile ReadProfile(object value){
        var fields=value as Dictionary<string,object>;
        if(fields==null)return null;
        return new Profile{Image=Field(fields,"image") as string,ClickSound=Field(fields,"clickSound") as string,
            PressSound=Field(fields,"pressSound") as string,TapSound=Field(fields,"tapSound") as string};
    }
    string AssetPath(string name,string extension){
        if(string.IsNullOrWhiteSpace(name))return null;
        try{
            if(Path.IsPathRooted(name) || name.Contains(":") || !extension.Equals(Path.GetExtension(name),StringComparison.OrdinalIgnoreCase))return null;
            var full=Path.GetFullPath(Path.Combine(folder,name));
            if(full.StartsWith(folder,StringComparison.OrdinalIgnoreCase) && File.Exists(full))return full;
        }catch(ArgumentException){}catch(IOException){}catch(NotSupportedException){}
        return null;
    }
    internal static DrawingImage ClipSheet(BitmapSource sheet,string clipPath){
        var drawing=new DrawingGroup();
        drawing.ClipGeometry=Geometry.Parse(File.ReadAllText(clipPath));
        drawing.Children.Add(new ImageDrawing(sheet,new System.Windows.Rect(0,0,sheet.PixelWidth,sheet.PixelHeight)));
        var result=new DrawingImage(drawing);result.Freeze();return result;
    }
    ImageSource ReadImage(string name){
        string path=AssetPath(name,".png");
        if(path==null)return null;
        ImageSource image;
        if(images.TryGetValue(path,out image))return image;
        try{
            using(var stream=File.OpenRead(path)){
                var decoder=new PngBitmapDecoder(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                var source=decoder.Frames[0];source.Freeze();
                string clip=Path.ChangeExtension(path,".clip");
                image=File.Exists(clip)?(ImageSource)ClipSheet(source,clip):source;
                if(imageOrder.Count==32)images.Remove(imageOrder.Dequeue());
                imageOrder.Enqueue(path);images.Add(path,image);
                return image;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(FormatException){}catch(NotSupportedException){}catch(OverflowException){}
        return null;
    }
    ImageSource ReadVariantImage(string name,string suffix,ImageSource idle){
        if(string.IsNullOrWhiteSpace(name) || idle==null)return null;
        var sheet=ReadImage(Path.ChangeExtension(name,suffix)) as BitmapSource;
        if(sheet==null)return null;
        var group=new DrawingGroup();
        var drawing=idle as DrawingImage;
        var original=drawing==null?null:drawing.Drawing as DrawingGroup;
        if(original!=null && original.ClipGeometry!=null){
            // Sheet-based portraits share one outline across all expressions.
            group.ClipGeometry=original.ClipGeometry;
            group.Children.Add(new ImageDrawing(sheet,new Rect(0,0,sheet.PixelWidth,sheet.PixelHeight)));
        }else{
            var sprite=idle as BitmapSource;
            if(sprite==null || sheet.PixelWidth<sprite.PixelWidth || sheet.PixelHeight<sprite.PixelHeight)return null;
            if(sheet.PixelWidth==sprite.PixelWidth && sheet.PixelHeight==sprite.PixelHeight)return sheet;
            // Transparent sprites are cropped from the lower-right of the source sheet.
            var crop=new Int32Rect(sheet.PixelWidth-sprite.PixelWidth,sheet.PixelHeight-sprite.PixelHeight,
                sprite.PixelWidth,sprite.PixelHeight);
            group.OpacityMask=new ImageBrush(sprite){Stretch=Stretch.Fill};
            group.Children.Add(new ImageDrawing(new CroppedBitmap(sheet,crop),new Rect(0,0,idle.Width,idle.Height)));
        }
        var result=new DrawingImage(group);result.Freeze();return result;
    }
    void EnsureLowImageLoaded(){
        if(lowLoaded)return;
        lowLoaded=true;
        if(selectedCustomKey!=null || activeBuiltInCrawler){lowImage=null;return;}
        if(ReferenceEquals(idleImage,defaultImage)){
            if(!defaultLowLoaded){
                defaultLowLoaded=true;
                defaultLowImage=ReadVariantImage(defaultImageName,".low.png",defaultImage);
            }
            lowImage=defaultLowImage;
            return;
        }
        lowImage=ReadVariantImage(currentSkinImageName,".low.png",idleImage);
    }
    void EnsureDozeImageLoaded(){
        if(dozeLoaded)return;
        dozeLoaded=true;
        if(selectedCustomKey!=null || activeBuiltInCrawler){dozeImage=null;return;}
        if(ReferenceEquals(idleImage,defaultImage)){
            if(!defaultDozeLoaded){
                defaultDozeLoaded=true;
                defaultDozeImage=ReadImage(Path.ChangeExtension(defaultImageName,".doze.png"));
            }
            dozeImage=defaultDozeImage;
            return;
        }
        dozeImage=string.IsNullOrWhiteSpace(currentSkinImageName)?null:ReadImage(Path.ChangeExtension(currentSkinImageName,".doze.png"));
    }
    void EnsureBlinkImageLoaded(){
        if(blinkLoaded)return;
        blinkLoaded=true;
        if(selectedCustomKey!=null || activeBuiltInCrawler){blinkImage=null;return;}
        if(ReferenceEquals(idleImage,defaultImage)){
            if(!defaultBlinkLoaded){
                defaultBlinkLoaded=true;
                defaultBlinkImage=ReadImage(Path.ChangeExtension(defaultImageName,".blink.png"));
                if(defaultBlinkImage==null){EnsureDozeImageLoaded();defaultBlinkImage=dozeImage;}
            }
            blinkImage=defaultBlinkImage;
            return;
        }
        blinkImage=string.IsNullOrWhiteSpace(currentSkinImageName)?null:ReadImage(Path.ChangeExtension(currentSkinImageName,".blink.png"));
        if(blinkImage==null){EnsureDozeImageLoaded();blinkImage=dozeImage;}
    }
    internal bool HasDozeImage(){
        EnsureDozeImageLoaded();
        return dozeImage!=null;
    }
    internal bool HasBlinkImage(){
        EnsureBlinkImageLoaded();
        return blinkImage!=null;
    }
    ImageSource[] CurrentAnimFrames(){
        if(activeShowFrames!=null && activeShowFrames.Length>0)return activeShowFrames;
        if(isWorking && activeWorkingFrames!=null && activeWorkingFrames.Length>0)return activeWorkingFrames;
        if(isLowWeekly && activeLowFrames!=null && activeLowFrames.Length>0)return activeLowFrames;
        if(activeIdleFrames!=null && activeIdleFrames.Length>0)return activeIdleFrames;
        return null;
    }
    ImageSource CurrentIdleFrame(){
        if(activeIdleFrames!=null && activeIdleFrames.Length>0)
            return activeIdleFrames[animFrameIndex%activeIdleFrames.Length];
        return idleImage;
    }
    internal void AdvanceSpriteFrame(){
        var frames=CurrentAnimFrames();
        if(frames==null || frames.Length<=1)return;
        animFrameIndex=(animFrameIndex+1)%frames.Length;
        UpdatePortraitSource();
    }
    internal void SetSpriteFrameIndex(long index){
        var frames=CurrentAnimFrames();
        if(frames==null || frames.Length<=1)return;
        int next=(int)(((index%frames.Length)+frames.Length)%frames.Length);
        if(next==animFrameIndex)return;
        animFrameIndex=next;
        UpdatePortraitSource();
    }
    void UpdatePortraitSource(){
        if(isPressed && pressedImage!=null){
            portrait.Source=pressedImage;
        }else if(quoteExpressionImage!=null){
            portrait.Source=quoteExpressionImage;
        }else if(activeShowFrames!=null && activeShowFrames.Length>0){
            portrait.Source=activeShowFrames[animFrameIndex%activeShowFrames.Length];
        }else if(isWorking && activeWorkingFrames!=null && activeWorkingFrames.Length>0){
            portrait.Source=activeWorkingFrames[animFrameIndex%activeWorkingFrames.Length];
        }else if(isLowWeekly){
            if(activeLowFrames!=null && activeLowFrames.Length>0){
                portrait.Source=activeLowFrames[animFrameIndex%activeLowFrames.Length];
            }else{
                EnsureLowImageLoaded();
                portrait.Source=lowImage??CurrentIdleFrame();
            }
        }else if(isDozing){
            EnsureDozeImageLoaded();
            portrait.Source=dozeImage??CurrentIdleFrame();
        }else if(isBlinking){
            EnsureBlinkImageLoaded();
            portrait.Source=blinkImage??CurrentIdleFrame();
        }else{
            portrait.Source=CurrentIdleFrame();
        }
    }
    internal void SetQuoteExpression(string suffix){
        if(string.Equals(quoteExpressionSuffix,suffix,StringComparison.OrdinalIgnoreCase))return;
        quoteExpressionSuffix=suffix;
        quoteExpressionImage=string.IsNullOrWhiteSpace(suffix) || selectedCustomKey!=null
            ?null:ReadVariantImage(currentSkinImageName,suffix,idleImage);
        UpdatePortraitSource();
    }
    internal void SetPressed(bool pressed){
        isPressed=pressed;
        UpdatePortraitSource();
    }
    internal void SetLowWeekly(bool low){
        if(isLowWeekly==low)return;
        isLowWeekly=low;
        UpdatePortraitSource();
    }
    internal void SetBlinking(bool blinking){
        if(isBlinking==blinking)return;
        isBlinking=blinking;
        UpdatePortraitSource();
    }
    internal void SetDozing(bool dozing){
        if(isDozing==dozing)return;
        isDozing=dozing;
        UpdatePortraitSource();
    }
    internal void SetWorking(bool working){
        if(isWorking==working)return;
        isWorking=working;
        animFrameIndex=0;
        UpdatePortraitSource();
    }
    internal void SetActiveShow(string showId){
        if(string.IsNullOrWhiteSpace(showId) || activeCustomSkin==null || activeCustomSkin.Shows==null){
            if(activeShowId==null && activeShowFrames==null)return;
            activeShowId=null;activeShow=null;activeShowFrames=null;
            animFrameIndex=0;
            UpdatePortraitSource();
            return;
        }
        showId=showId.Trim();
        if(string.Equals(activeShowId,showId,StringComparison.OrdinalIgnoreCase) && activeShowFrames!=null && activeShowFrames.Length>0)return;
        CustomSkinShow found=null;
        foreach(var s in activeCustomSkin.Shows){
            if(string.Equals(s.Id,showId,StringComparison.OrdinalIgnoreCase)){found=s;break;}
        }
        if(found==null){
            activeShowId=null;activeShow=null;activeShowFrames=null;
            animFrameIndex=0;
            UpdatePortraitSource();
            return;
        }
        // Release previous show frames first so only one HD showcase strip is resident in RAM at a time.
        activeShowId=null;activeShow=null;activeShowFrames=null;
        var frames=CustomSkins.LoadSpriteFrames(found.FilePath,found.Frames);
        if(frames!=null && frames.Length>0){
            activeShowId=found.Id;
            activeShow=found;
            activeShowFrames=frames;
        }
        animFrameIndex=0;
        UpdatePortraitSource();
    }
    Profile ProfileFor(string modelId){
        Profile profile=null;
        if(!string.IsNullOrWhiteSpace(modelId)){
            string name=modelId.Trim();
            if(!models.TryGetValue(name,out profile)){
                int last=name.LastIndexOf(' ');
                if(last>0 && EffortSuffix.IsMatch(name.Substring(last+1)))
                    models.TryGetValue(name.Substring(0,last),out profile);
            }
            if(profile==null && name.IndexOf("claude",StringComparison.OrdinalIgnoreCase)>=0){
                models.TryGetValue("Claude娘",out profile);
                if(profile==null)models.TryGetValue("Claude",out profile);
            }
            if(profile==null){
                // The host label format varies ("Gemini 4 Carbon", "Gemini Carbon", "Gemini 4 Hydrogen Tiered"...),
                // so fall back to matching any word of the label against the character names.
                foreach(string word in name.Split(new[]{' ','(',')','-','_',','},StringSplitOptions.RemoveEmptyEntries)){
                    Profile hit;
                    if(models.TryGetValue(word,out hit) && hit!=null){profile=hit;break;}
                }
            }
        }
        return profile;
    }
    internal void ReloadCustomSkins(string skinsDir){
        customSkinsDir=skinsDir;
        customSkins.Clear();
        customIdleCache.Clear();
        customPressedCache.Clear();
        customIdleFramesCache.Clear();
        customLowFramesCache.Clear();
        customWorkingFramesCache.Clear();
        selectedCustomKey=null;
        activeCustomSkin=null;
        activeBuiltInCrawler=false;
        activeBuiltInCrawlerFile=null;
        forcePortraitRefresh=true;
        activeIdleFrames=null;
        activeLowFrames=null;
        activeWorkingFrames=null;
        activeShowFrames=null;
        activeShow=null;
        activeShowId=null;
        animFrameIndex=0;
        string bundledDir=Path.Combine(folder,"skins");
        if(Directory.Exists(bundledDir)){
            foreach(var info in CustomSkins.LoadAll(bundledDir)){
                info.IsBundled=true;
                customSkins[info.Key]=info;
            }
        }
        if(string.IsNullOrWhiteSpace(skinsDir))return;
        foreach(var info in CustomSkins.LoadAll(skinsDir)){
            info.IsBundled=false;
            customSkins[info.Key]=info;
        }
    }
    internal void SetCrawlerMode(bool enabled){
        crawlerMode=enabled;
    }
    internal bool IsPatrolCustomSkin(string key){
        if(string.IsNullOrWhiteSpace(key))return false;
        CustomSkinInfo info;
        return customSkins.TryGetValue(key,out info) && info.Patrol;
    }
    internal bool HasCustomSkin(string key){
        return !string.IsNullOrWhiteSpace(key) && customSkins.ContainsKey(key);
    }
    bool TryLoadBuiltInCrawlerFrames(string imageName,out string resolvedFile,out ImageSource[] frames){
        resolvedFile=null;frames=null;
        string candidate=string.IsNullOrWhiteSpace(imageName)?null:Path.ChangeExtension(imageName,".crawler.png");
        string path=AssetPath(candidate,".png");
        if(path==null){
            candidate=Path.ChangeExtension(defaultImageName,".crawler.png");
            path=AssetPath(candidate,".png");
        }
        if(path==null)return false;
        if(builtInCrawlerFramesCache.TryGetValue(path,out frames) && frames!=null && frames.Length>0){
            resolvedFile=path;
            return true;
        }
        frames=CustomSkins.LoadSpriteFrames(path,3);
        if(frames==null || frames.Length==0)return false;
        builtInCrawlerFramesCache[path]=frames;
        resolvedFile=path;
        return true;
    }
    bool TryLoadCustomImages(CustomSkinInfo info,out ImageSource idle,out ImageSource pressed,out ImageSource[] idleFrames,out ImageSource[] lowFrames,out ImageSource[] workingFrames){
        idle=null;pressed=null;idleFrames=null;lowFrames=null;workingFrames=null;
        if(info==null)return false;
        if(customIdleCache.TryGetValue(info.Key,out idle)){
            customPressedCache.TryGetValue(info.Key,out pressed);
            customIdleFramesCache.TryGetValue(info.Key,out idleFrames);
            customLowFramesCache.TryGetValue(info.Key,out lowFrames);
            customWorkingFramesCache.TryGetValue(info.Key,out workingFrames);
            return idle!=null;
        }
        if(info.IdleFrames>1){
            idleFrames=CustomSkins.LoadSpriteFrames(info.IdlePath,info.IdleFrames);
            if(idleFrames==null || idleFrames.Length==0)return false;
            idle=idleFrames[0];
            if(!string.IsNullOrWhiteSpace(info.PressedPath)){
                var pf=CustomSkins.LoadSpriteFrames(info.PressedPath,1);
                if(pf!=null && pf.Length>0)pressed=pf[0];
            }
            if(!string.IsNullOrWhiteSpace(info.LowPath)){
                lowFrames=CustomSkins.LoadSpriteFrames(info.LowPath,Math.Max(1,info.LowFrames));
            }
            if(!string.IsNullOrWhiteSpace(info.WorkingPath)){
                workingFrames=CustomSkins.LoadSpriteFrames(info.WorkingPath,Math.Max(1,info.WorkingFrames));
            }
            if(customIdleCache.Count>=4 && !customIdleCache.ContainsKey(info.Key)){
            // Cap resident animated custom skin bitmaps so switching skins never leaks unbounded RAM.
            customIdleCache.Clear();
            customPressedCache.Clear();
            customIdleFramesCache.Clear();
            customLowFramesCache.Clear();
            customWorkingFramesCache.Clear();
        }
        customIdleCache[info.Key]=idle;
            customPressedCache[info.Key]=pressed;
            customIdleFramesCache[info.Key]=idleFrames;
            customLowFramesCache[info.Key]=lowFrames;
            customWorkingFramesCache[info.Key]=workingFrames;
            return true;
        }
        BitmapSource croppedIdle,croppedPressed;
        int sw,sh;Int32Rect crop;
        if(!CustomSkins.LoadPairAligned(info.IdlePath,info.PressedPath,out croppedIdle,out croppedPressed,out sw,out sh,out crop))return false;
        info.SourceWidth=sw;info.SourceHeight=sh;
        info.CroppedWidth=croppedIdle.PixelWidth;info.CroppedHeight=croppedIdle.PixelHeight;
        idle=croppedIdle;
        pressed=croppedPressed;
        if(!string.IsNullOrWhiteSpace(info.LowPath)){
            lowFrames=CustomSkins.LoadSpriteFrames(info.LowPath,Math.Max(1,info.LowFrames));
        }
        if(!string.IsNullOrWhiteSpace(info.WorkingPath)){
            workingFrames=CustomSkins.LoadSpriteFrames(info.WorkingPath,Math.Max(1,info.WorkingFrames));
        }
        if(customIdleCache.Count>=4 && !customIdleCache.ContainsKey(info.Key)){
            // Cap resident animated custom skin bitmaps so switching skins never leaks unbounded RAM.
            customIdleCache.Clear();
            customPressedCache.Clear();
            customIdleFramesCache.Clear();
            customLowFramesCache.Clear();
            customWorkingFramesCache.Clear();
        }
        customIdleCache[info.Key]=idle;
        customPressedCache[info.Key]=pressed;
        customIdleFramesCache[info.Key]=null;
        customLowFramesCache[info.Key]=lowFrames;
        customWorkingFramesCache[info.Key]=workingFrames;
        return true;
    }
    internal void Select(string modelId,string pinnedName=null){
        var profile=ProfileFor(modelId);
        CustomSkinInfo customSkin=null;
        if(!string.IsNullOrWhiteSpace(pinnedName) && pinnedName.StartsWith(CustomSkinInfo.IdPrefix,StringComparison.OrdinalIgnoreCase))
            customSkins.TryGetValue(pinnedName,out customSkin);
        if(customSkin!=null){
            if(!string.Equals(selectedCustomKey,customSkin.Key,StringComparison.OrdinalIgnoreCase)){
                ImageSource cIdle,cPressed;
                ImageSource[] cIdleFrames,cLowFrames,cWorkingFrames;
                if(TryLoadCustomImages(customSkin,out cIdle,out cPressed,out cIdleFrames,out cLowFrames,out cWorkingFrames)){
                    idleImage=cIdle;
                    pressedImage=cPressed;
                    activeIdleFrames=cIdleFrames;
                    activeLowFrames=cLowFrames;
                    activeWorkingFrames=cWorkingFrames;
                    activeShowFrames=null;activeShow=null;activeShowId=null;
                    activeCustomSkin=customSkin;
                    activeBuiltInCrawler=false;
                    activeBuiltInCrawlerFile=null;
                    animFrameIndex=0;
                    lowImage=(cLowFrames!=null && cLowFrames.Length>0)?cLowFrames[0]:null;lowLoaded=true;
                    dozeImage=null;dozeLoaded=true;
                    blinkImage=null;blinkLoaded=true;
                    quoteExpressionSuffix=null;quoteExpressionImage=null;
                    currentSkinImageName=null;
                    selectedCustomKey=customSkin.Key;
                    forcePortraitRefresh=false;
                    selectedPortrait=null;
                    portrait.Stretch=Stretch.Uniform;
                    UpdatePortraitSource();
                }else{
                    customSkin=null;
                }
            }
        }
        if(customSkin==null){
            var skin=pinnedName==null?profile:(string.Equals(pinnedName,"Gemini",StringComparison.OrdinalIgnoreCase)?null:ProfileFor(pinnedName));
            bool usedBuiltInCrawler=false;
            if(crawlerMode){
                string targetName=(skin==null || string.IsNullOrWhiteSpace(skin.Image))?defaultImageName:skin.Image;
                string resolvedCrawler;
                ImageSource[] crawlerFrames;
                if(TryLoadBuiltInCrawlerFrames(targetName,out resolvedCrawler,out crawlerFrames)){
                    usedBuiltInCrawler=true;
                    if(forcePortraitRefresh || selectedCustomKey!=null || !activeBuiltInCrawler || !string.Equals(activeBuiltInCrawlerFile,resolvedCrawler,StringComparison.OrdinalIgnoreCase)){
                        idleImage=crawlerFrames[0];
                        pressedImage=null;
                        activeIdleFrames=crawlerFrames;
                        activeLowFrames=null;
                        activeWorkingFrames=null;
                        activeShowFrames=null;activeShow=null;activeShowId=null;
                        activeCustomSkin=null;
                        selectedCustomKey=null;
                        activeBuiltInCrawler=true;
                        activeBuiltInCrawlerFile=resolvedCrawler;
                        forcePortraitRefresh=false;
                        currentSkinImageName=null;
                        animFrameIndex=0;
                        lowImage=null;lowLoaded=true;
                        dozeImage=null;dozeLoaded=true;
                        blinkImage=null;blinkLoaded=true;
                        quoteExpressionSuffix=null;quoteExpressionImage=null;
                        portrait.Stretch=Stretch.Uniform;
                        selectedPortrait=skin;
                        UpdatePortraitSource();
                    }else{
                        selectedPortrait=skin;
                    }
                }
            }
            if(!usedBuiltInCrawler && (forcePortraitRefresh || selectedCustomKey!=null || activeBuiltInCrawler || skin!=selectedPortrait)){
                var image=skin==null?null:ReadImage(skin.Image);
                idleImage=image??defaultImage;
                currentSkinImageName=image==null?defaultImageName:skin.Image;
                pressedImage=image==null?defaultPressedImage:ReadVariantImage(skin.Image,".pressed.png",image);
                activeCustomSkin=null;
                activeBuiltInCrawler=false;
                activeBuiltInCrawlerFile=null;
                forcePortraitRefresh=false;
                activeIdleFrames=null;
                activeLowFrames=null;
                activeWorkingFrames=null;
                activeShowFrames=null;activeShow=null;activeShowId=null;
                animFrameIndex=0;
                lowImage=null;lowLoaded=false;
                dozeImage=null;dozeLoaded=false;
                blinkImage=null;blinkLoaded=false;
                quoteExpressionSuffix=null;quoteExpressionImage=null;
                selectedPortrait=skin;
                selectedCustomKey=null;
                portrait.Stretch=image==null?defaultStretch:Stretch.Uniform;
                UpdatePortraitSource();
            }
        }
        if(profile!=selected){
            ClickSoundPath=(profile==null?null:AssetPath(profile.ClickSound,".wav"))??defaultSound;
            PressSoundPath=(profile==null?null:AssetPath(profile.PressSound,".wav"))??defaultPressSound;
            TapSoundPath=(profile==null?null:AssetPath(profile.TapSound,".wav"))??DefaultTapSound;
            selected=profile;
        }
    }
}
