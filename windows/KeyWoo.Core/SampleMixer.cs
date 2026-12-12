namespace KeyWoo.Core;

public readonly record struct MixerSnapshot(long Attacks,long Releases,long Dropped,int ActiveVoices,float Peak);
/// Bounded command queue and 24 preallocated voices. Read never opens files,
/// decodes, awaits the UI, or allocates sample arrays. WASAPI pulls continuously.
public sealed class SampleMixer {
    public const int VoiceLimit=24,QueueLimit=256;
    public const float MaximumVolume = 16f;
    private readonly CommandQueue<Command> commands=new(QueueLimit);
    private readonly Voice[] voices=new Voice[VoiceLimit];
    private readonly SamplePack[] styles;
    private readonly SamplePack[] hiFiStyles;
    private readonly bool normalize;
    private readonly Dictionary<int,Held> held=[]; // physical hook thread only
    private int epoch=1,previewEpoch=1,variant,enabled=1;
    private long serial,attacks,releases,dropped;
    private float volume=.5f,smoothed=.5f,peak;
    private int currentStyle,hiFiEnabled;
    private int spaceStyle = -1, enterStyle = -1, backspaceStyle = -1;
    private int adaptiveTyping = 1, largeKeyWeight;
    private float releaseGain = 1;
    private int renderEpoch = 1, renderPreviewEpoch = 1;
    private TypingCadence physicalCadence, previewCadence;
    private static readonly int[] ReleasePriority = [49, 36, 51, 76];

    // Frame counts use the mixer's 48 kHz clock; both physical and preview
    // playback behave the same whether rendered offline or through WASAPI.
    private struct TypingCadence {
        private long? lastAttack;
        private long? previousGap;
        private float decay;
        public float TailDecay(long frame, bool attack) {
            if (lastAttack is not long last) {
                if (attack) lastAttack = frame;
                decay = 1;
                return 1;
            }
            long gap = frame - last;
            if (!attack) return gap < 6720 ? decay : 1;
            if (gap < 384) return decay; // Keys in a chord share an onset.
            long slowerGap = Math.Max(previousGap ?? long.MaxValue, gap);
            previousGap = gap;
            lastAttack = frame;
            float strength = (6720 - Math.Clamp(slowerGap, 2640L, 6720L)) / 4080f;
            return decay = 1 - strength * .00052f;
        }
    }
    private readonly record struct Held(int Variant,int Epoch,SamplePack Pack,float Weight);
    private readonly record struct Command(SampleClip? Clip,bool Down,int Key,int Epoch,bool Preview,int PreviewEpoch,float Weight,bool Adaptive);
    private struct Voice { public SampleClip? Clip; public int Cursor,Delay,Fade,Epoch,Key,PreviewEpoch; public bool Down,Preview; public long Serial,Start; public float Gain,TailGain,TailDecay; }
    private long position;
    public SampleMixer(SampleBank bank,bool normalizationEnabled=true) {
        normalize=normalizationEnabled;
        styles=bank.Presets.Select(preset=>bank.Packs[preset.Id]).ToArray();
        hiFiStyles=styles.Select(style=>bank.HiFiPacks.GetValueOrDefault(style.Id,style)).ToArray();
        currentStyle=Array.FindIndex(styles,style=>style.Id==SampleBank.DefaultPreset);
    }
    public string Style { get=>styles[Volatile.Read(ref currentStyle)].Id; set { int index=Array.FindIndex(styles,style=>style.Id==value); if(index<0) return; if(Interlocked.Exchange(ref currentStyle,index)!=index) Reset(); } }
    public bool HiFiEnabled {
        get=>Volatile.Read(ref hiFiEnabled)!=0;
        set {
            int next=value?1:0;
            // Match macOS: switching recording quality stops only the preview.
            // A real key still releases using the pack captured at key-down.
            if(Interlocked.Exchange(ref hiFiEnabled,next)!=next)CancelPreview();
        }
    }
    public float Volume {
        get => Volatile.Read(ref volume);
        set => Volatile.Write(ref volume, float.IsFinite(value) ? Math.Clamp(value, 0, MaximumVolume) : 0);
    }
    public bool Enabled { get=>Volatile.Read(ref enabled)!=0; set { if(Interlocked.Exchange(ref enabled,value?1:0)!=(value?1:0)) Reset(); } }
    public void Reset(){CancelPreview();Interlocked.Increment(ref epoch);}
    public int CancelPreview()=>Interlocked.Increment(ref previewEpoch);
    public bool IsPreviewCurrent(int generation)=>generation==Volatile.Read(ref previewEpoch);
    public bool AdaptiveTyping {
        get => Volatile.Read(ref adaptiveTyping) != 0;
        set => Volatile.Write(ref adaptiveTyping, value ? 1 : 0);
    }
    public float ReleaseGain {
        get => Volatile.Read(ref releaseGain);
        set => Volatile.Write(ref releaseGain, float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 1);
    }
    public string LargeKeyWeight {
        get => Volatile.Read(ref largeKeyWeight) switch { -1 => "light", 1 => "strong", _ => "original" };
        set => Volatile.Write(ref largeKeyWeight, value switch { "light" => -1, "strong" => 1, _ => 0 });
    }
    public string? SpacePreset { get => OverrideId(ref spaceStyle); set => SetOverride(ref spaceStyle, value); }
    public string? EnterPreset { get => OverrideId(ref enterStyle); set => SetOverride(ref enterStyle, value); }
    public string? BackspacePreset { get => OverrideId(ref backspaceStyle); set => SetOverride(ref backspaceStyle, value); }
    private string? OverrideId(ref int slot) {
        int index = Volatile.Read(ref slot);
        return index < 0 ? null : styles[index].Id;
    }
    private void SetOverride(ref int slot, string? id) {
        int index = id is null ? -1 : Array.FindIndex(styles, pack => pack.Id == id);
        if (Interlocked.Exchange(ref slot, index) != index) CancelPreview();
    }
    private SamplePack SelectedPack(int code) {
        int index = code switch {
            49 => Volatile.Read(ref spaceStyle),
            36 or 76 => Volatile.Read(ref enterStyle),
            51 => Volatile.Read(ref backspaceStyle),
            _ => -1
        };
        if (index < 0) index = Volatile.Read(ref currentStyle);
        return (HiFiEnabled ? hiFiStyles : styles)[index];
    }
    private float WeightFor(int code) {
        if (code is not (49 or 36 or 76 or 51)) return 1;
        return Volatile.Read(ref largeKeyWeight) switch { -1 => .72f, 1 => 1.35f, _ => 1 };
    }
    public int? ReleasePreviewKey() {
        foreach (int code in ReleasePriority)
            if (SelectedPack(code).Get(code, false, 0) is not null) return code;
        for (int code = 0; code < 128; code++)
            if (code is not (49 or 36 or 76 or 51) && SelectedPack(code).Get(code, false, 0) is not null) return code;
        return null;
    }
    public void Physical(PhysicalKey key,bool down) {
        if(down) {
            CancelPreview();
            var state=new Held(Interlocked.Increment(ref variant),Volatile.Read(ref epoch),SelectedPack(key.MacCode),WeightFor(key.MacCode)); held[key.Id]=state;
            Submit(state.Pack.Get(key.MacCode,true,state.Variant),true,key.Id,state.Epoch,false,state.Weight);
        } else if(held.Remove(key.Id,out var state)) Submit(state.Pack.Get(key.MacCode,false,state.Variant),false,key.Id,state.Epoch,false,state.Weight);
    }
    public void Preview(int macCode,bool down,int token,int? previewGeneration=null) {
        int revision=previewGeneration??Volatile.Read(ref previewEpoch);
        if(!IsPreviewCurrent(revision))return;
        int generation=Volatile.Read(ref epoch);
        Submit(SelectedPack(macCode).Get(macCode,down,token),down,macCode,generation,true,WeightFor(macCode),revision);
    }
    private void Submit(SampleClip? clip,bool down,int key,int generation,bool preview,float weight,int previewGeneration=0) {
        if(!Enabled) return;
        if (!down) {
            weight *= ReleaseGain;
            if (weight == 0) clip = null;
        }
        if(!commands.TryEnqueue(new(clip,down,key,generation,preview,previewGeneration,weight,AdaptiveTyping)))Interlocked.Increment(ref dropped);
    }
    private void Add(Command command) {
        if(command.Down) Interlocked.Increment(ref attacks);else Interlocked.Increment(ref releases);
        if(command.Clip is null) return;
        float cadence = command.Preview ? previewCadence.TailDecay(position,command.Down)
                                        : physicalCadence.TailDecay(position,command.Down);
        float tailDecay = command.Adaptive ? cadence : 1;
        int slot=-1,active=0,delay=0;long oldest=long.MaxValue;
        for(int i=0;i<voices.Length;i++) {
            ref var v=ref voices[i];if(v.Clip is null){if(slot<0)slot=i;continue;}active++;
            if(command.Down && v.Preview == command.Preview && tailDecay < v.TailDecay) v.TailDecay = tailDecay;
            if(!command.Down&&v.Down&&v.Key==command.Key&&v.Preview==command.Preview)
                delay=Math.Max(delay,Math.Max(0,(command.Preview?3360:576)-(int)(position-v.Start)));
        }
        if(slot<0) for(int i=0;i<voices.Length;i++) if(voices[i].Serial<oldest){oldest=voices[i].Serial;slot=i;}
        voices[slot]=new Voice{Clip=command.Clip,Cursor=0,Delay=delay,Fade=-1,Epoch=command.Epoch,Key=command.Key,Down=command.Down,Preview=command.Preview,PreviewEpoch=command.PreviewEpoch,Serial=++serial,Start=position,TailGain=1,TailDecay=tailDecay,Gain=command.Weight*(normalize?command.Clip.NormalizationGain:1)/MathF.Sqrt(1+.08f*Math.Max(0,active-8))};
    }
    public void Read(Span<float> output) {
        output.Clear();float top=0;int budget=QueueLimit;
        for(int frame=0;frame<output.Length/2;frame++,position++) {
            if((frame&63)==0) {
                int generation=Volatile.Read(ref epoch);
                int previewGeneration=Volatile.Read(ref previewEpoch);
                if (renderEpoch != generation || renderPreviewEpoch != previewGeneration) {
                    if (renderEpoch != generation) physicalCadence = default;
                    previewCadence = default;
                    renderEpoch = generation;
                    renderPreviewEpoch = previewGeneration;
                }
                for(int i=0;i<voices.Length;i++) if(voices[i].Clip is not null&&voices[i].Fade<0&&
                    (voices[i].Epoch!=generation||(voices[i].Preview&&voices[i].PreviewEpoch!=previewGeneration))) {
                    if(voices[i].Delay>0)voices[i].Clip=null;else voices[i].Fade=240;
                }
                while(budget>0&&commands.TryDequeue(out var command)) {
                    budget--;
                    // A UI reset can advance the epoch after this 64-frame
                    // block began. The dequeued press may already belong to
                    // that new epoch; do not discard it using the stale one.
                    if(command.Epoch==Volatile.Read(ref epoch)&&Enabled&&
                        (!command.Preview||IsPreviewCurrent(command.PreviewEpoch)))Add(command);
                }
            }
            float l=0,r=0;
            for(int i=0;i<voices.Length;i++) {
                ref var v=ref voices[i]; if(v.Clip is null)continue;
                if(v.Delay>0){v.Delay--;continue;}
                float gain=v.Gain*(v.Fade>=0?v.Fade/240f:1);
                if (v.TailDecay < 1 && v.Cursor >= 864) {
                    v.TailGain *= v.TailDecay;
                    gain *= v.TailGain;
                }
                l+=v.Clip.Samples[v.Cursor*2]*gain;r+=v.Clip.Samples[v.Cursor*2+1]*gain;
                v.Cursor++;if(v.Fade>=0)v.Fade--;
                if(v.Cursor>=v.Clip.Frames||v.Fade==0)v.Clip=null;
            }
            smoothed+=(Volume-smoothed)*.004158f;
            l=Limit(l*Math.Min(1,smoothed))*Math.Max(1,smoothed);r=Limit(r*Math.Min(1,smoothed))*Math.Max(1,smoothed);
            if(smoothed>2){l=BoostLimit(l);r=BoostLimit(r);}
            if(!Enabled||Volume==0)l=r=0;
            output[frame*2]=l;output[frame*2+1]=r;top=Math.Max(top,Math.Max(Math.Abs(l),Math.Abs(r)));
        }
        Volatile.Write(ref peak,top);
    }
    public MixerSnapshot Snapshot=>new(Interlocked.Read(ref attacks),Interlocked.Read(ref releases),Interlocked.Read(ref dropped),voices.Count(v=>v.Clip is not null),Volatile.Read(ref peak));
    private static float BoostLimit(float value)=>Math.Abs(value)<=.84f?value:MathF.CopySign(.84f+.14f*MathF.Tanh((Math.Abs(value)-.84f)/.14f),value);
    private static float Limit(float value)=>Math.Abs(value)<=.25f?value:MathF.CopySign(.25f+.17f*MathF.Tanh((Math.Abs(value)-.25f)/.17f),value);
}
