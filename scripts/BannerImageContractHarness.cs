using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class BannerImageContractHarness
{
    private const BindingFlags All=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    private static readonly JArray Captures=new JArray();
    private static PopupForm popup;
    private static PictureBox picture;
    private static int checks;
    private static string root;
    private static void Check(bool value,string message) { if(!value) throw new Exception(message); checks++; }
    private static object Call(string name,params object[] args)
    {
        try { return typeof(PopupForm).GetMethod(name,All).Invoke(popup,args); }
        catch(TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static JObject Snapshot(Image image)
    {
        if(image==null) return null;
        var bitmap=(Bitmap)image; var pixels=new JArray();
        for(int y=0;y<bitmap.Height;y++) for(int x=0;x<bitmap.Width;x++) pixels.Add(bitmap.GetPixel(x,y).ToArgb());
        return new JObject { ["width"]=image.Width,["height"]=image.Height,["pixel_format"]=(int)image.PixelFormat,["pixels"]=pixels };
    }
    private static bool Disposed(Bitmap bitmap)
    {
        try { bitmap.GetPixel(0,0); return false; } catch(ArgumentException) { return true; }
    }
    private static void Exclusive(string path)
    {
        using(var held=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) Check(held.CanWrite,"source file is closed after loading/failure");
    }
    private static bool Load(string name,string path,bool expected)
    {
        bool result=(bool)Call("TryLoadBannerImage",path); Check(result==expected,name+" exact success result"); Check(!picture.IsHandleCreated,"banner assignment creates no native window handle");
        var snapshot=Snapshot(picture.Image);
        Captures.Add(new JObject { ["case"]=name,["loaded"]=result,["image"]=snapshot==null?JValue.CreateNull():snapshot });
        return result;
    }
    private static void Save(string path,ImageFormat format,bool alpha=false)
    {
        using(var bitmap=new Bitmap(3,2,PixelFormat.Format32bppArgb))
        {
            Color[] colors={Color.Red,Color.Lime,Color.Blue,Color.White,Color.Black,Color.Yellow};
            for(int y=0;y<2;y++) for(int x=0;x<3;x++) bitmap.SetPixel(x,y,colors[y*3+x]);
            if(alpha) bitmap.SetPixel(0,0,Color.FromArgb(128,255,0,0));
            bitmap.Save(path,format);
        }
    }
    private static string Log()
    {
        if(!File.Exists(SettingsService.LogFilePath)) return "";
        using(var file=new FileStream(SettingsService.LogFilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(file)) return reader.ReadToEnd();
    }
    private static void Barrier()
    {
        string marker="banner-fixture-"+Guid.NewGuid().ToString("N"); LoggingService.AppendToLog("Banner Fixture Barrier",marker);
        DateTime deadline=DateTime.UtcNow.AddSeconds(4);
        while(DateTime.UtcNow<deadline) { if(Log().Contains(marker)) { checks++; return; } Thread.Sleep(10); }
        throw new TimeoutException("actual banner logger did not reach fixture barrier");
    }
    private static void Cases()
    {
        string png=Path.Combine(root,"fixture.png"),bmp=Path.Combine(root,"fixture.bmp"),jpeg=Path.Combine(root,"fixture.jpg"),alpha=Path.Combine(root,"alpha.png"),bad=Path.Combine(root,"bad.png");
        Save(png,ImageFormat.Png); Save(bmp,ImageFormat.Bmp); Save(jpeg,ImageFormat.Jpeg); Save(alpha,ImageFormat.Png,true); File.WriteAllText(bad,"not an image");
        var sentinel=new Bitmap(1,1); sentinel.SetPixel(0,0,Color.Magenta); picture.Image=sentinel;
        foreach(string path in new[]{null,""," ",Path.Combine(root,"missing.png"),root,"invalid\0path"})
        {
            Load("missing "+Captures.Count,path,false); Check(ReferenceEquals(sentinel,picture.Image) && !Disposed(sentinel),"nonexistent path retains previous live image");
        }
        Barrier(); Check(!Log().Contains("WebHub Banner Load Error"),"missing paths do not produce failure diagnostics");
        Load("PNG",png,true); Check(Disposed(sentinel),"successful replacement disposes previous image");
        Check(picture.Image.Width==3 && picture.Image.Height==2 && ((Bitmap)picture.Image).GetPixel(0,0).ToArgb()==Color.Red.ToArgb(),"PNG dimensions and explicit pixel preserved"); Exclusive(png);
        var previous=(Bitmap)picture.Image; var snapshot=Snapshot(previous);
        File.WriteAllText(png,"incomplete replacement"); Load("invalid replacement retains image",png,false);
        Check(ReferenceEquals(previous,picture.Image) && JToken.DeepEquals(snapshot,Snapshot(previous)),"failed read retains usable detached image"); Exclusive(png);
        Save(png,ImageFormat.Png); Load("valid replacement recovery",png,true); Check(Disposed(previous),"successful recovery disposes old image");
        previous=(Bitmap)picture.Image;
        using(var writer=new FileStream(png,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite))
        {
            Load("shared writer allowed",png,true); Check(writer.CanWrite,"load does not close caller-owned writer");
        }
        Check(Disposed(previous),"shared read still replaces/disposes old image"); previous=(Bitmap)picture.Image;
        using(var held=new FileStream(png,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) Load("exclusive lock failure",png,false);
        Check(ReferenceEquals(previous,picture.Image) && !Disposed(previous),"locked path retains old image");
        Load("exclusive lock recovery",png,true); Check(Disposed(previous),"lock recovery replaces/disposes old image"); Exclusive(png);
        previous=(Bitmap)picture.Image; Load("corrupt image",bad,false); Check(ReferenceEquals(previous,picture.Image) && !Disposed(previous),"corrupt data leaves previous image intact"); Exclusive(bad);
        File.WriteAllBytes(bad,new byte[0]); Load("empty image",bad,false); Exclusive(bad);
        Barrier(); Check(Log().Contains("WebHub Banner Load Error") && Log().Contains(png+"\n") && Log().Contains(bad+"\n"),"actual failures retain diagnostic title and source path");
        typeof(PopupForm).GetField("_pbWebHubBanner",All).SetValue(popup,null);
        var unused=new Bitmap(1,1); Call("ReplaceBannerImage",unused); Check(Disposed(unused),"missing PictureBox disposes passed owned image");
        Load("valid no-picture path",png,true); Check(ReferenceEquals(previous,picture.Image) && !Disposed(previous),"no-picture path leaves unrelated control unchanged"); Exclusive(png);
        typeof(PopupForm).GetField("_pbWebHubBanner",All).SetValue(popup,picture);
        for(int round=0;round<3;round++)
        foreach(string path in new[]{png,bmp,jpeg,alpha})
        {
            previous=(Bitmap)picture.Image; Load(Path.GetFileName(path)+"/"+round,path,true);
            Check(Disposed(previous) && picture.Image.Width==3 && picture.Image.Height==2,"repeated formats replace and dispose old bitmap"); Exclusive(path);
        }
        Check(((Bitmap)picture.Image).GetPixel(0,0).A==128,"alpha PNG retains transparency");
        snapshot=Snapshot(picture.Image); File.Delete(alpha); Check(JToken.DeepEquals(snapshot,Snapshot(picture.Image)),"display bitmap stays usable after original file deletion");
        previous=(Bitmap)picture.Image; Call("ReplaceBannerImage",new object[]{null}); Check(picture.Image==null && Disposed(previous),"explicit clear disposes previous image");
        Load("recovery after explicit clear",png,true);
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify(); root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\"; string sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("banner-image-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase),"isolated GUID banner root");
            string path=Path.Combine(root,"default_settings.local.json"); var defaults=JObject.Parse(File.ReadAllText(path)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; File.WriteAllText(path,defaults.ToString());
            SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads=true,PromptHubUrl="",ApiKey=null,OcrApiKey=null });
            popup=(PopupForm)FormatterServices.GetUninitializedObject(typeof(PopupForm));
            using(picture=new PictureBox())
            {
                typeof(PopupForm).GetField("_pbWebHubBanner",All).SetValue(popup,picture);
                LoggingService.StartLogger();
                try { Cases(); }
                finally { LoggingService.StopLogger(); Image last=picture.Image; picture.Image=null; last?.Dispose(); }
            }
            using(var hash=SHA256.Create()) Console.WriteLine("Banner images SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
            Console.WriteLine("Banner images passed: "+checks+" actual file/decoder/PictureBox/lifetime checks; "+Captures.Count+" pixel/result captures; no real cache, network or visible windows.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
