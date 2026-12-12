using System.Text.Json;
using KeyWoo.Core;
namespace KeyWoo.Windows;
internal sealed class Settings {
    private readonly SemaphoreSlim writer=new(1,1);
    public int Schema {get;set;}=1;
    public string Platform {get;set;}="windows";
    public string Language {get;set;}="system";
    public string Appearance {get;set;}="system";
    public string Preset {get;set;}=SampleBank.DefaultPreset;
    public string[] FavoriteSoundIds {get;set;}=[];
    public bool HiFiEnabled {get;set;}
    public double Volume {get;set;}=.5;
    public double PreviousVolume {get;set;}=1;
    public bool Muted {get;set;}
    public bool Paused {get;set;}
    public bool QuickPanelPinned {get;set;}
    public int? QuickPanelX {get;set;}
    public int? QuickPanelY {get;set;}
    public bool AdaptiveTyping {get;set;}=true;
    public string LargeKeyWeight {get;set;}="original";
    public double ReleaseGain {get;set;}=1;
    public string? SpacePreset {get;set;}
    public string? EnterPreset {get;set;}
    public string? BackspacePreset {get;set;}
    public string? OutputDeviceId {get;set;}
    public string? OutputDeviceName {get;set;}
    public string DesktopStyle {get;set;}="edgeGlow";
    public bool FollowSystemAudio {get;set;}
    public bool KeyBurstEnabled {get;set;}
    public bool KeyBurstFlashes {get;set;}=true;
    public double KeyBurstIntensity {get;set;}=1;
    // Keep the original JSON key so existing opacity choices survive updates.
    public double KeyBurstBrightness {get;set;}=1;
    public bool MappingEnabled {get;set;}
    public List<InputRule> Rules {get;set;}=[];
    public static string DataDirectory=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KeyWoo");
    private static string FilePath=>Path.Combine(DataDirectory,"settings.json");
    public static Settings Load(out string? error) => Load(FilePath, out error);
    internal static Settings Load(string path, out string? error) {
        error=null;
        try {
            if(!File.Exists(path))return new();
            var s=JsonSerializer.Deserialize<Settings>(File.ReadAllText(path))??new();
            if(s.Schema!=1||s.Platform!="windows")throw new JsonException("Unsupported settings schema/platform");
            s.Volume=double.IsFinite(s.Volume)?Math.Clamp(s.Volume,0,SampleMixer.MaximumVolume):.5;
            if(!double.IsFinite(s.PreviousVolume)||s.PreviousVolume<=0)s.PreviousVolume=1;
            s.PreviousVolume=Math.Min(s.PreviousVolume,SampleMixer.MaximumVolume);
            s.ReleaseGain=double.IsFinite(s.ReleaseGain)?Math.Clamp(s.ReleaseGain,0,1):1;
            if(s.LargeKeyWeight is not ("light" or "original" or "strong"))s.LargeKeyWeight="original";
            if(string.IsNullOrWhiteSpace(s.OutputDeviceId)){s.OutputDeviceId=null;s.OutputDeviceName=null;}
            s.KeyBurstIntensity=double.IsFinite(s.KeyBurstIntensity)?Math.Clamp(s.KeyBurstIntensity,.4,1.5):1;
            s.KeyBurstBrightness=double.IsFinite(s.KeyBurstBrightness)?Math.Clamp(s.KeyBurstBrightness,.25,1):1;
            if(s.DesktopStyle is not ("edgeGlow" or "energy" or "pulse" or "burst"))s.DesktopStyle="edgeGlow";
            if(string.IsNullOrWhiteSpace(s.Preset))s.Preset=SampleBank.DefaultPreset;
            s.FavoriteSoundIds=(s.FavoriteSoundIds??[]).Where(id=>!string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
            if(s.Language is not ("system" or "zh" or "en"))s.Language="system";
            if(s.Appearance is not ("system" or "light" or "dark"))s.Appearance="system";
            s.Rules=(s.Rules??[]).Where(r=>r is not null).ToList();return s;
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException) {error=ex.Message;return new();}
    }
    public Task SaveAsync() => SaveAsync(FilePath);
    internal async Task SaveAsync(string path) {
        await writer.WaitAsync().ConfigureAwait(false);
        try{await AtomicJson.WriteTextAsync(path,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true})).ConfigureAwait(false);}
        finally{writer.Release();}
    }
}
