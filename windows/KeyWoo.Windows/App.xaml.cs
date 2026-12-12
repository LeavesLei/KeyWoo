using System.Text.Json;
using System.Windows;
using KeyWoo.Core;
namespace KeyWoo.Windows;
public partial class App : System.Windows.Application {
    private Mutex? instance;
    protected override void OnStartup(StartupEventArgs e) {
        base.OnStartup(e);
        if(e.Args.Length==2&&e.Args[0]=="--verify-assets") {
            try {
                var bank=new SampleBank(Path.Combine(AppContext.BaseDirectory,"Assets","KeyboardSounds"));
                var hashes=new Dictionary<string,string>();
                var hiFiHashes=new Dictionary<string,string>();
                if(!bank.Packs.ContainsKey(SampleBank.StreetBeatPreset))throw new InvalidDataException("Missing Street Beat kit");
                foreach(var preset in bank.Presets) {
                    string original=RenderPreset(bank,preset.Id,false);
                    hashes.Add(preset.Id,original);
                    if(preset.Category==SoundCategory.Synthesized)continue;
                    if(!bank.HiFiPacks.ContainsKey(preset.Id))throw new InvalidDataException("Missing verified Hi-Fi recording: "+preset.Id);
                    string restored=RenderPreset(bank,preset.Id,true);
                    if(restored==original)throw new InvalidDataException("Hi-Fi playback matches Original: "+preset.Id);
                    hiFiHashes.Add(preset.Id,restored);
                }
                if(hashes.Values.Distinct().Count()!=hashes.Count)throw new InvalidDataException("Duplicate preset PCM");
                var errors=new Dictionary<string,string>();
                T? Verify<T>(string name,Func<T> check) where T:class {
                    try {return check();}
                    catch(Exception error) {errors.Add(name,error.ToString());return null;}
                }
                var soundMix=Verify("soundMix",()=>VerifyPackagedMix(bank));
                var keyBurst=Verify("keyBurst",()=>KeyBurstVerification.Run(e.Args[1]));
                var edgeGlow=Verify("edgeGlow",()=>EdgeGlowVerification.Run(e.Args[1]));
                var panelRhythms=Verify("panelRhythms",()=>PanelRhythmVerification.Run(e.Args[1]));
                var statistics=Verify("statistics",()=>StatisticsVerification.Run(e.Args[1]));
                var ui=Verify("ui",()=>InterfaceVerification.Run(e.Args[1],bank));
                bool passed=errors.Count==0;
                File.WriteAllText(e.Args[1],JsonSerializer.Serialize(new{passed,presets=hashes,hiFiPresets=hiFiHashes,soundMix,keyBurst,edgeGlow,panelRhythms,statistics,ui,errors,deviceTested=false},new JsonSerializerOptions{WriteIndented=true}));Shutdown(passed?0:1);
            } catch(Exception ex){File.WriteAllText(e.Args[1],JsonSerializer.Serialize(new{passed=false,error=ex.ToString()}));Shutdown(1);}
            return;
        }
        instance=new Mutex(true,"Local\\KeyWoo.Windows",out bool first);
        if(!first) {
            foreach(string title in new[]{"KeyWoo","键舞"}){var handle=Native.FindWindow(null,title);if(handle!=IntPtr.Zero){Native.ShowWindow(handle,9);Native.SetForegroundWindow(handle);break;}}
            Shutdown();return;
        }
        var window=new MainWindow();MainWindow=window;window.Show();
    }
    private static object VerifyPackagedMix(SampleBank bank) {
        // Compare actual PCM from the installed Hi-Fi companions and physical-key path.
        var key = new PhysicalKey(0x20, 0x39);
        (float[] Attack, float[] Release) Render(bool mixed, float gain) {
            var mixer = new SampleMixer(bank) {
                Style = mixed ? "rainy75" : "panda", SpacePreset = mixed ? "panda" : null,
                HiFiEnabled = true, Volume = .03f, ReleaseGain = gain
            };
            mixer.Read(new float[9600]);
            mixer.Physical(key, true);
            var attack = new float[48000];
            mixer.Read(attack);
            mixer.Physical(key, false);
            var release = new float[48000];
            mixer.Read(release);
            return (attack, release);
        }
        var original = Render(false, 1);
        var mixed = Render(true, 1);
        var muted = Render(true, 0);
        var half = Render(true, .5f);
        if (!mixed.Attack.SequenceEqual(original.Attack) || !mixed.Release.SequenceEqual(original.Release)
            || !mixed.Attack.SequenceEqual(muted.Attack) || !mixed.Attack.SequenceEqual(half.Attack)
            || !mixed.Release.Any(x=>Math.Abs(x)>.00001f) || muted.Release.Any(x=>x!=0)
            || !half.Release.SequenceEqual(mixed.Release.Select(x=>x*.5f)))
            throw new InvalidDataException("Installed key mix or independent release level does not match the recorded PCM.");
        return new { basePreset="rainy75", spacePreset="panda", hiFi=true, separateReleaseLevels=new[]{0,50,100} };
    }
    private static string RenderPreset(SampleBank bank,string id,bool hiFi) {
        var mixer=new SampleMixer(bank){Style=id,HiFiEnabled=hiFi,Volume=1};
        mixer.Physical(new PhysicalKey(0x41,0x1E),true);
        var pcm=new float[48000];
        mixer.Read(pcm);
        if(!pcm.Any(v=>Math.Abs(v)>.0001f)||pcm.Any(v=>!float.IsFinite(v)))
            throw new InvalidDataException($"Silent/non-finite {(hiFi?"Hi-Fi":"Original")} preset: {id}");
        byte[] bytes=new byte[pcm.Length*sizeof(float)];
        Buffer.BlockCopy(pcm,0,bytes,0,bytes.Length);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
    }
    protected override void OnExit(ExitEventArgs e){instance?.Dispose();base.OnExit(e);}
}
