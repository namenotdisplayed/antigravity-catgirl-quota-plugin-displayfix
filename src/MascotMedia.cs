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
    bool isPressed,isLowWeekly,isBlinking,isDozing;
    internal bool IsLowWeekly {get{return isLowWeekly;}}
    internal bool IsDozing {get{return isDozing;}}
    internal bool IsBlinking {get{return isBlinking;}}
    internal bool IsClaudeSkin {get{return selectedCustomKey==null && string.Equals(currentSkinImageName,"claude.png",StringComparison.OrdinalIgnoreCase);}}
    readonly Stretch defaultStretch;
    readonly string defaultSound,defaultPressSound;
    readonly Dictionary<string,ImageSource> images=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
    readonly Queue<string> imageOrder=new Queue<string>();
    readonly Dictionary<string,CustomSkinInfo> customSkins=new Dictionary<string,CustomSkinInfo>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ImageSource> customIdleCache=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ImageSource> customPressedCache=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
    string customSkinsDir;
    string selectedCustomKey;
    Profile selected;
    Profile selectedPortrait;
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
        if(selectedCustomKey!=null){lowImage=null;return;}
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
        if(selectedCustomKey!=null){dozeImage=null;return;}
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
        if(selectedCustomKey!=null){blinkImage=null;return;}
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
    void UpdatePortraitSource(){
        if(isPressed){
            portrait.Source=pressedImage??idleImage;
        }else if(quoteExpressionImage!=null){
            portrait.Source=quoteExpressionImage;
        }else if(isLowWeekly){
            EnsureLowImageLoaded();
            portrait.Source=lowImage??idleImage;
        }else if(isDozing){
            EnsureDozeImageLoaded();
            portrait.Source=dozeImage??idleImage;
        }else if(isBlinking){
            EnsureBlinkImageLoaded();
            portrait.Source=blinkImage??idleImage;
        }else{
            portrait.Source=idleImage;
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
        }
        return profile;
    }
    internal void ReloadCustomSkins(string skinsDir){
        customSkinsDir=skinsDir;
        customSkins.Clear();
        customIdleCache.Clear();
        customPressedCache.Clear();
        selectedCustomKey=null;
        if(string.IsNullOrWhiteSpace(skinsDir))return;
        foreach(var info in CustomSkins.LoadAll(skinsDir)){
            customSkins[info.Key]=info;
        }
    }
    internal bool HasCustomSkin(string key){
        return !string.IsNullOrWhiteSpace(key) && customSkins.ContainsKey(key);
    }
    bool TryLoadCustomImages(CustomSkinInfo info,out ImageSource idle,out ImageSource pressed){
        idle=null;pressed=null;
        if(info==null)return false;
        if(customIdleCache.TryGetValue(info.Key,out idle)){
            customPressedCache.TryGetValue(info.Key,out pressed);
            return idle!=null;
        }
        BitmapSource croppedIdle,croppedPressed;
        int sw,sh;Int32Rect crop;
        if(!CustomSkins.LoadPairAligned(info.IdlePath,info.PressedPath,out croppedIdle,out croppedPressed,out sw,out sh,out crop))return false;
        info.SourceWidth=sw;info.SourceHeight=sh;
        info.CroppedWidth=croppedIdle.PixelWidth;info.CroppedHeight=croppedIdle.PixelHeight;
        idle=croppedIdle;
        pressed=croppedPressed;
        customIdleCache[info.Key]=idle;
        customPressedCache[info.Key]=pressed;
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
                if(TryLoadCustomImages(customSkin,out cIdle,out cPressed)){
                    idleImage=cIdle;
                    pressedImage=cPressed??cIdle;
                    lowImage=null;lowLoaded=true;
                    dozeImage=null;dozeLoaded=true;
                    blinkImage=null;blinkLoaded=true;
                    quoteExpressionSuffix=null;quoteExpressionImage=null;
                    currentSkinImageName=null;
                    selectedCustomKey=customSkin.Key;
                    selectedPortrait=null;
                    portrait.Stretch=Stretch.Uniform;
                    UpdatePortraitSource();
                }else{
                    customSkin=null;
                }
            }
        }
        if(customSkin==null){
            var skin=pinnedName==null?profile:(pinnedName=="Gemini"?null:ProfileFor(pinnedName));
            if(selectedCustomKey!=null || skin!=selectedPortrait){
                var image=skin==null?null:ReadImage(skin.Image);
                idleImage=image??defaultImage;
                currentSkinImageName=image==null?defaultImageName:skin.Image;
                pressedImage=image==null?defaultPressedImage:ReadVariantImage(skin.Image,".pressed.png",image);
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
