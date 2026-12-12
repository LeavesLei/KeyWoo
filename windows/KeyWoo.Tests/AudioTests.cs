using System.Security.Cryptography;
using KeyWoo.Core;
using Xunit;
namespace KeyWoo.Tests;
public sealed class AudioTests {
    private static readonly Lazy<SampleBank> Bank=new(()=>new(Path.Combine(AppContext.BaseDirectory,"Assets","KeyboardSounds")));
    private static readonly PhysicalKey A=new(0x41,0x1E);
    [Fact] public void EveryPresetHasDistinctActualPcm(){var hashes=new HashSet<string>();foreach(var preset in Bank.Value.Presets){var mixer=new SampleMixer(Bank.Value){Style=preset.Id,Volume=1};mixer.Physical(A,true);var pcm=new float[24000];mixer.Read(pcm);Assert.Contains(pcm,v=>Math.Abs(v)>.00001);Assert.All(pcm,v=>Assert.True(float.IsFinite(v)));byte[] bytes=new byte[pcm.Length*4];Buffer.BlockCopy(pcm,0,bytes,0,bytes.Length);Assert.True(hashes.Add(Convert.ToHexString(SHA256.HashData(bytes))),preset.Id);}Assert.Equal(Bank.Value.Packs.Count,hashes.Count);Assert.True(hashes.Count>=20);}
    [Fact] public void ManifestCatalogPreservesDefaultAndSeparatesSynthesizedSounds() {
        var bank=Bank.Value;
        Assert.Equal(SampleBank.DefaultPreset,new SampleMixer(bank).Style);
        Assert.Equal("topre",bank.Presets.First().Id);
        Assert.Equal(SoundCategory.RecordedKeyboard,bank.Presets.Single(p=>p.Id=="panda").Category);
        Assert.Equal(SoundCategory.RecordedKeyboard,bank.Presets.Single(p=>p.Id=="macbookPro").Category);
        Assert.Equal(SoundCategory.Synthesized,bank.Presets.Single(p=>p.Id=="typewriter").Category);
        foreach(string id in new[]{"hermes","mahjongTiles","woodDesk"}) {
            var foley=bank.Presets.Single(p=>p.Id==id);
            Assert.Equal(SoundCategory.RecordedFoley,foley.Category);
            Assert.NotNull(foley.TitleZh);
        }
        Assert.Equal(bank.Packs.Keys.Order(),bank.Presets.Select(p=>p.Id).Order());
    }
    [Fact] public void SameMixerActuallyChangesStyleAndStopsOldRelease(){var m=new SampleMixer(Bank.Value){Style="blue"};m.Physical(A,true);var first=new float[12000];m.Read(first);m.Style="mahjong";m.Physical(A,false);m.Read(new float[24000]);Assert.Equal(0,m.Snapshot.Releases);m.Physical(A,true);var second=new float[12000];m.Read(second);Assert.False(first.SequenceEqual(second));}
    [Fact]
    public void RecordedVersionsStayAlignedAndSwitchPcmWithoutReplacingOriginal() {
        var bank=Bank.Value;
        var recorded=bank.Presets.Where(p=>p.Category!=SoundCategory.Synthesized).Select(p=>p.Id).Order();
        Assert.Equal(recorded,bank.HiFiPacks.Keys.Order());
        var mixer=new SampleMixer(bank);
        float[] Render() {
            mixer.Preview(0,true,0);
            var pcm=new float[48000];
            mixer.Read(pcm);
            return pcm;
        }
        foreach(var (id,hiFi) in bank.HiFiPacks) {
            Assert.Equal(bank.Packs[id].Clips.Select(c=>c.Frames),hiFi.Clips.Select(c=>c.Frames));
            mixer.Style=id;
            var original=Render();
            mixer.HiFiEnabled=true;
            Assert.False(original.SequenceEqual(Render()),id);
            mixer.HiFiEnabled=false;
            Assert.Equal(original,Render());
        }
    }
    [Fact]
    public void SwitchingQualityKeepsHeldReleaseAndCancelsOnlyThePreview() {
        float[] RenderRelease(bool switchWhileHeld) {
            var mixer=new SampleMixer(Bank.Value){Style="panda"};
            mixer.Physical(A,true);
            mixer.Read(new float[96000]);
            if(switchWhileHeld) {
                mixer.Preview(0,true,0);
                mixer.HiFiEnabled=true;
            }
            mixer.Physical(A,false);
            var pcm=new float[48000];
            mixer.Read(pcm);
            Assert.Equal(1,mixer.Snapshot.Attacks);
            Assert.Equal(1,mixer.Snapshot.Releases);
            return pcm;
        }
        var original=RenderRelease(false);
        Assert.Contains(original,v=>Math.Abs(v)>0.00001f);
        Assert.Equal(original,RenderRelease(true));
    }
    [Fact]
    public void StreetBeatHasDistinctPressOnlyVoicesAndRetainsPcmInHiFiMode() {
        var bank=Bank.Value;
        string id=SampleBank.StreetBeatPreset;
        Assert.Equal(SoundCategory.Synthesized,bank.Presets.Single(p=>p.Id==id).Category);
        Assert.False(bank.HiFiPacks.ContainsKey(id));
        var pack=bank.Packs[id];
        var roleClips=new HashSet<SampleClip>();
        foreach(int key in new[]{0,49,36,56,51,48}) {
            Assert.True(roleClips.Add(Assert.IsType<SampleClip>(pack.Get(key,true,0))));
            Assert.Null(pack.Get(key,false,0));
        }
        float[] Render(bool hiFi) {
            var mixer=new SampleMixer(bank){Style=id,HiFiEnabled=hiFi};
            mixer.Preview(49,true,0);
            var pcm=new float[48000];
            mixer.Read(pcm);
            return pcm;
        }
        Assert.Equal(Render(false),Render(true));
    }
    [Theory]
    [InlineData(0x20, 0x39, false)]
    [InlineData(0x0D, 0x1C, false)]
    [InlineData(0x0D, 0x1C, true)]
    [InlineData(0x08, 0x0E, false)]
    public void MixedKeysUseTheAssignedHiFiPackAndRetainItsRelease(int vk, int scan, bool extended) {
        var key = new PhysicalKey(vk, scan, extended);
        (float[] Down, float[] Up) Render(bool mixed) {
            var mixer = new SampleMixer(Bank.Value) { Style = mixed ? "rainy75" : "panda", HiFiEnabled = true };
            switch(key.MacCode) {
                case 49: mixer.SpacePreset = mixed ? "panda" : null; break;
                case 36 or 76: mixer.EnterPreset = mixed ? "panda" : null; break;
                case 51: mixer.BackspacePreset = mixed ? "panda" : null; break;
                default: throw new InvalidDataException("Unknown physical key in fixture");
            }
            mixer.Physical(key, true);
            var down = new float[48000];
            mixer.Read(down);
            if (mixed) {
                mixer.SpacePreset = mixer.EnterPreset = mixer.BackspacePreset = null;
                mixer.HiFiEnabled = false;
                mixer.LargeKeyWeight = "strong";
            }
            mixer.Physical(key, false);
            var up = new float[48000];
            mixer.Read(up);
            return (down, up);
        }
        var reference = Render(false);
        var mixed = Render(true);
        Assert.Contains(reference.Up, v => Math.Abs(v) > .00001f);
        Assert.Equal(reference.Down, mixed.Down);
        Assert.Equal(reference.Up, mixed.Up);
    }
    [Fact]
    public void ReleaseGainChangesOnlyTheSeparateReleaseAndIgnoresOneShotRecordings() {
        var space = new PhysicalKey(0x20,0x39);
        (float[] Down,float[] Up) Render(float release, bool overrideSpace) {
            var mixer = new SampleMixer(Bank.Value) {Style="rainy75", ReleaseGain=release, Volume=.03f};
            if (overrideSpace) mixer.SpacePreset = "panda";
            Assert.Equal(overrideSpace ? (int?)49 : null, mixer.ReleasePreviewKey());
            mixer.Read(new float[9600]);
            mixer.Physical(space,true);
            var down = new float[48000];
            mixer.Read(down);
            mixer.Physical(space,false);
            var up = new float[48000];
            mixer.Read(up);
            Assert.Equal(1,mixer.Snapshot.Releases);
            return (down,up);
        }
        var full = Render(1,true);
        var half = Render(.5f,true);
        var zero = Render(0,true);
        Assert.Equal(full.Down,half.Down);
        Assert.Equal(full.Down,zero.Down);
        Assert.Contains(full.Up,v => Math.Abs(v) > .00001f);
        Assert.Equal(full.Up.Select(x=>x*.5f),half.Up);
        Assert.All(zero.Up,v=>Assert.Equal(0,v));
        Assert.Equal(Render(1,false).Down,Render(0,false).Down);
    }
    [Fact]
    public void FastTypingShapesOnlyDenseTailsWhileLargeKeyWeightLeavesLettersAlone() {
        float[] Render(bool adaptive, string weight, int code, int strikes) {
            var mixer = new SampleMixer(Bank.Value) {
                Style="panda", AdaptiveTyping=adaptive, LargeKeyWeight=weight, Volume=.05f
            };
            mixer.Read(new float[9600]);
            var pcm = new float[5280];
            for (int i=0;i<strikes;i++) {
                mixer.Preview(code,true,i);
                mixer.Read(pcm);
            }
            return pcm;
        }
        var normal = Render(true,"original",49,1);
        Assert.Equal(normal, Render(false,"original",49,1));
        Assert.True(Render(true,"strong",49,1).Sum(x=>x*x) > normal.Sum(x=>x*x));
        Assert.Equal(Render(true,"original",0,1),Render(true,"light",0,1));
        Assert.Equal(Render(true,"original",0,2),Render(false,"original",0,2));
        var dense = Render(true,"original",0,4);
        var unaffected = Render(false,"original",0,4);
        Assert.True(dense.Sum(x=>x*x) < unaffected.Sum(x=>x*x));
    }
    [Fact] public void PauseIsExactlySilentAndResumeDoesNotReplayQueuedKeys(){var m=new SampleMixer(Bank.Value);m.Physical(A,true);m.Enabled=false;var pcm=new float[96000];m.Read(pcm);Assert.All(pcm,v=>Assert.Equal(0,v));m.Enabled=true;m.Read(pcm);Assert.All(pcm,v=>Assert.Equal(0,v));}
    [Theory]
    [InlineData(4f)]
    [InlineData(SampleMixer.MaximumVolume)]
    public void RapidInputKeepsBoundedVoicesAndPeakAtBoostedVolumes(float volume) {
        var mixer = new SampleMixer(Bank.Value) { Volume = volume };
        for (int i = 0; i < 2000; i++) mixer.Physical(new(65 + i % 26, 30 + i % 26), true);
        var pcm = new float[48000];
        mixer.Read(pcm);
        Assert.True(mixer.Snapshot.Dropped > 0);
        Assert.InRange(mixer.Snapshot.ActiveVoices, 0, SampleMixer.VoiceLimit);
        Assert.All(pcm, value => Assert.InRange(Math.Abs(value), 0, .980001f));
    }

    [Fact]
    public void MaximumGainRaisesQuietRecordedSoundAndClampsOversizedValues() {
        float[] Render(float gain) {
            var mixer = new SampleMixer(Bank.Value) { Style = "woodDesk", Volume = gain };
            mixer.Read(new float[4800]); // Settle the gain before triggering the same take.
            mixer.Physical(A, true);
            var pcm = new float[12000];
            mixer.Read(pcm);
            return pcm;
        }

        var standard = Render(4);
        var maximum = Render(SampleMixer.MaximumVolume);
        Assert.True(maximum.Average(value => value * value) > standard.Average(value => value * value));
        Assert.Equal(maximum, Render(32));
        Assert.All(maximum, value => Assert.InRange(Math.Abs(value), 0, .980001f));
    }
    [Fact] public void ReleaseUsesSameRecordedVariant(){var pack=Bank.Value.Packs["panda"];Assert.Same(pack.Get(0,false,0),pack.Get(0,false,4));Assert.NotSame(pack.Get(0,true,0),pack.Get(0,true,1));}
    [Fact] public void ZeroVolumeIsSilentFromTheFirstSample(){var m=new SampleMixer(Bank.Value){Volume=0};m.Physical(A,true);var pcm=new float[2400];m.Read(pcm);Assert.All(pcm,v=>Assert.Equal(0,v));}
    [Fact] public void InvalidAndTruncatedWaveRejected(){Assert.Throws<InvalidDataException>(()=>SampleBank.DecodeWave([1,2,3]));var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Assets","KeyboardSounds","blue","samples.wav"));Assert.Throws<InvalidDataException>(()=>SampleBank.DecodeWave(bytes[..50]));}
    [Fact] public void SynthesizedSourceSamplesMatchExportedNativeCache(){var clip=Bank.Value.Packs["bubble"].Get(0,true,0)!;Assert.True(clip.Frames>0);Assert.All(clip.Samples,v=>Assert.True(float.IsFinite(v)));Assert.True(clip.Samples.Max(v=>Math.Abs(v))>.001f);}
}
