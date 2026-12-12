using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using KeyWoo.Core;

namespace KeyWoo.Windows;

public sealed partial class MainWindow {
    private sealed record SoundChoice(string Id,string Label);
    private static readonly int[] MixKeys=[49,36,51];
    private bool soundSettingsExpanded,mixExpanded,updatingChoices,updatingOutputs;
    private bool SoundMuted=>settings.Muted||settings.Volume<=0;
    private Button? muteButton,retryAudioButton,mixShortcut,releasePreview;
    private Slider? volumeSlider,releaseSlider;
    private TextBlock? releaseValue,releaseHelp,outputStatus;
    private FrameworkElement? releaseControls;
    private Expander? soundSettingsSection,mixSection;
    private ComboBox? outputPicker;
    private readonly Dictionary<int,ComboBox> mixPickers=[];
    private string? MixId(int code)=>code switch{49=>settings.SpacePreset,36=>settings.EnterPreset,_=>settings.BackspacePreset};
    private string MixKeyName(int code)=>code switch{49=>T("空格","Space"),36=>T("回车","Enter"),_=>T("退格","Backspace")};

    private IEnumerable<SoundPreset> OrderedPresets()=> (soundBank?.Presets??[])
        .OrderBy(p=>Array.IndexOf(SoundOrder,p.Id) is int i && i>=0?i:SoundOrder.Length)
        .ThenBy(PresetName,StringComparer.CurrentCultureIgnoreCase);

    private void SetMix(int code,string? id) {
        switch(code){
            case 49:settings.SpacePreset=id;break;
            case 36:settings.EnterPreset=id;break;
            case 51:settings.BackspacePreset=id;break;
        }
        if(audio is not null)ApplySoundSettings(audio.Mixer);
        RefreshSoundSettings();
        SaveSoon();
    }
    private void ApplySoundSettings(SampleMixer mixer) {
        mixer.Style=settings.Preset;
        mixer.HiFiEnabled=settings.HiFiEnabled;
        mixer.AdaptiveTyping=settings.AdaptiveTyping;
        mixer.LargeKeyWeight=settings.LargeKeyWeight;
        mixer.ReleaseGain=(float)settings.ReleaseGain;
        mixer.SpacePreset=settings.SpacePreset;
        mixer.EnterPreset=settings.EnterPreset;
        mixer.BackspacePreset=settings.BackspacePreset;
    }
    private void ApplyPlaybackState() {
        if(audio is null)return;
        audio.Mixer.Volume=SoundMuted?0:(float)settings.Volume;
        audio.Mixer.Enabled=enabled&&!sessionLocked&&!powerSuspended&&!SoundMuted;
    }
    private void ToggleSoundMute() {
        if(SoundMuted) {
            settings.Muted=false;
            if(settings.Volume<=0) {
                settings.Volume=settings.PreviousVolume;
                if(volumeSlider is not null)volumeSlider.Value=ControlScale.KeyboardVolume.DisplayValue(settings.Volume);
            }
        } else {
            settings.PreviousVolume=settings.Volume;
            settings.Muted=true;
            preview?.Cancel();
        }
        ApplyPlaybackState();UpdateSoundSummary();RefreshQuickPanel();SaveSoon();
    }
    private void ConnectSoundOutput(){
        if(soundBank is null)return;
        if(audio is null) {
            audio=new AudioOutput(soundBank);
            audio.Failed+=message=>Dispatcher.InvokeAsync(()=>ShowAudioError(message));
            audio.Recovered+=()=>{ClearAudioError();RefreshOutputChoices();};
        }
        foreach(int code in MixKeys)
            if(MixId(code) is {} id&&!soundBank.Packs.ContainsKey(id))SetMix(code,null);
        audio.OutputDeviceId=settings.OutputDeviceId;
        ApplySoundSettings(audio.Mixer);ApplyPlaybackState();
        RefreshMixChoices();
        audio.Start();ClearAudioError();RefreshOutputChoices();
    }
    private void RetryAudio(){
        if(soundBank is null||closing)return;
        try{
            if(audio is null)ConnectSoundOutput();
            else {audio.Restart();ClearAudioError();RefreshOutputChoices();}
        }catch(Exception ex){ShowAudioError(ex.Message);}
    }
    private ComboBox SoundPicker(string label,string id,double width=195){
        var box=new ComboBox{Width=width,MaxDropDownHeight=330,DisplayMemberPath=nameof(SoundChoice.Label),SelectedValuePath=nameof(SoundChoice.Id)};
        AutomationProperties.SetName(box,label);
        AutomationProperties.SetAutomationId(box,id);
        return box;
    }
    private Expander SoundSettingsDisclosure(){
        mixPickers.Clear();
        var content=Panel();
        var adaptive=new CheckBox{Content=T("自适应快打","Adaptive fast typing"),IsChecked=settings.AdaptiveTyping,
            ToolTip=T("快打时轻收尾音，让每一下更清楚。","Shortens the sound tail slightly during rapid typing.")};
        AutomationProperties.SetAutomationId(adaptive,"keyboard-adaptive-typing");
        adaptive.Click+=(_,_)=>{
            settings.AdaptiveTyping=adaptive.IsChecked==true;
            if(audio is not null)audio.Mixer.AdaptiveTyping=settings.AdaptiveTyping;
            SaveSoon();
        };
        content.Children.Add(adaptive);
        var weight=SoundPicker(T("大键轻重","Large-key weight"),"keyboard-large-key-weight");
        weight.ItemsSource=new SoundChoice[]{new("light",T("轻柔","Light")),new("original",T("原声","Original")),new("strong",T("突出","Strong"))};
        weight.SelectedValue=settings.LargeKeyWeight;
        weight.SelectionChanged+=async(_,_)=>{
            if(building||weight.SelectedValue is not string mode||mode==settings.LargeKeyWeight)return;
            settings.LargeKeyWeight=mode;
            if(audio is not null)audio.Mixer.LargeKeyWeight=mode;
            SaveSoon();await PreviewKey(49);
        };
        content.Children.Add(PreferenceRow(T("大键轻重","Large-key weight"),weight));
        content.Children.Add(ReleaseControls());
        mixSection=MixControls();content.Children.Add(mixSection);
        outputPicker=SoundPicker(T("输出设备","Output device"),"keyboard-output-device");
        outputPicker.DropDownOpened+=(_,_)=>RefreshOutputChoices();
        outputPicker.SelectionChanged+=(_,_)=>{
            if(updatingOutputs||building||outputPicker.SelectedItem is not SoundChoice selected)return;
            string? next=string.IsNullOrEmpty(selected.Id)?null:selected.Id;
            if(next==settings.OutputDeviceId)return;
            settings.OutputDeviceId=next;settings.OutputDeviceName=next is null?null:selected.Label;
            if(audio is not null){audio.OutputDeviceId=next;RetryAudio();}
            RefreshSoundSettings();SaveSoon();
        };
        content.Children.Add(PreferenceRow(T("输出设备","Output device"),outputPicker));
        outputStatus=Text("",12,true);content.Children.Add(outputStatus);
        var disclosure=new Expander{IsExpanded=soundSettingsExpanded,Content=content};
        soundSettingsSection=disclosure;
        AutomationProperties.SetAutomationId(disclosure,"keyboard-sound-settings");
        disclosure.Expanded+=(_,e)=>{if(e.OriginalSource==disclosure){soundSettingsExpanded=true;RefreshOutputChoices();RefreshSoundSettings();}};
        disclosure.Collapsed+=(_,e)=>{if(e.OriginalSource==disclosure){soundSettingsExpanded=false;RefreshSoundSettings();}};
        RefreshMixChoices();RefreshOutputChoices();RefreshSoundSettings();
        return disclosure;
    }
    private StackPanel ReleaseControls(){
        var panel=Panel();
        var right=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        releaseSlider=new Slider{Minimum=0,Maximum=1,Value=settings.ReleaseGain,SmallChange=.01,LargeChange=.1,Width=106,VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetAutomationId(releaseSlider,"keyboard-release-gain");
        AutomationProperties.SetName(releaseSlider,T("回弹声","Release sound"));
        releaseValue=Text("",12,true);releaseValue.Width=39;releaseValue.TextAlignment=TextAlignment.Right;releaseValue.VerticalAlignment=VerticalAlignment.Center;
        releasePreview=MakeButton("▶",async(_,_)=>{if(ReleaseKey() is int key)await PreviewKey(key);});
        AutomationProperties.SetName(releasePreview,T("试听回弹声","Preview release sound"));
        AutomationProperties.SetAutomationId(releasePreview,"keyboard-release-preview");soundPreviewButtons.Add(releasePreview);
        double dragStart=0;
        releaseSlider.AddHandler(Thumb.DragStartedEvent,new DragStartedEventHandler((_,_)=>dragStart=settings.ReleaseGain));
        releaseSlider.AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler(async(_,_)=>{
            if(dragStart!=settings.ReleaseGain&&ReleaseKey() is int key)await PreviewKey(key);
        }));
        releaseSlider.ValueChanged+=(_,_)=>{
            if(building)return;
            settings.ReleaseGain=releaseSlider.Value;
            if(audio is not null)audio.Mixer.ReleaseGain=(float)settings.ReleaseGain;
            releaseValue.Text=settings.ReleaseGain.ToString("P0");SaveSoon();
        };
        right.Children.Add(releaseSlider);right.Children.Add(releaseValue);right.Children.Add(releasePreview);
        releaseControls=right;
        mixShortcut=MakeButton(T("混搭音色","Mix sounds"),(_,_)=>{if(mixSection is not null)mixSection.IsExpanded=true;});
        AutomationProperties.SetAutomationId(mixShortcut,"keyboard-release-open-mix");
        var action=new Grid();action.Children.Add(right);action.Children.Add(mixShortcut);
        panel.Children.Add(PreferenceRow(T("回弹声","Release sound"),action));
        releaseHelp=Text(T("此音色按下与回弹录在一起。给大键选择独立回弹的音色即可调节。","This recording includes the release in the keystroke. Mix in a sound with separate releases to adjust it."),12,true);
        panel.Children.Add(releaseHelp);
        return panel;
    }
    private int? ReleaseKey(){
        if(audio is not null)return audio.Mixer.ReleasePreviewKey();
        if(soundBank is null)return null;
        foreach(int code in new[]{0,49,36,51}){
            var id=MixKeys.Contains(code)?MixId(code)??settings.Preset:settings.Preset;
            if(soundBank.Packs.TryGetValue(id,out var pack)&&pack.Get(code,false,0) is not null)return code;
        }
        return null;
    }
    private Expander MixControls(){
        var panel=Panel();
        foreach(int code in MixKeys){
            string name=MixKeyName(code);
            var row=new DockPanel{Margin=new Thickness(0,3,0,3)};
            var listen=MakeButton("▶",async(_,_)=>await PreviewKey(code));
            AutomationProperties.SetName(listen,T("试听","Preview ")+name);
            AutomationProperties.SetAutomationId(listen,"keyboard-mix-preview-"+code);
            soundPreviewButtons.Add(listen);DockPanel.SetDock(listen,Dock.Right);row.Children.Add(listen);
            var picker=SoundPicker(name,"keyboard-mix-"+code,212);
            mixPickers[code]=picker;
            picker.SelectionChanged+=async(_,_)=>{
                if(building||updatingChoices||picker.SelectedValue is not string selected)return;
                string? id=string.IsNullOrEmpty(selected)?null:selected;
                if(MixId(code)==id)return;
                SetMix(code,id);await PreviewKey(code);
            };
            row.Children.Add(PreferenceRow(name,picker));panel.Children.Add(row);
        }
        var section=new Expander{IsExpanded=mixExpanded,Content=panel,Margin=new Thickness(0,3,0,5)};
        AutomationProperties.SetAutomationId(section,"keyboard-mix-settings");
        section.Expanded+=(_,e)=>{if(e.OriginalSource==section){mixExpanded=true;RefreshSoundSettings();}};
        section.Collapsed+=(_,e)=>{if(e.OriginalSource==section){mixExpanded=false;RefreshSoundSettings();}};
        return section;
    }
    private void RefreshMixChoices(){
        var choices=new List<SoundChoice>{new("",T("跟随当前音色","Follow current sound"))};
        foreach(var p in OrderedPresets().OrderByDescending(p=>IsSoundFavorite(p.Id)))
            choices.Add(new(p.Id,(IsSoundFavorite(p.Id)?"★  ":"")+PresetName(p)));
        updatingChoices=true;
        try{foreach(var (code,box) in mixPickers){box.ItemsSource=choices;box.SelectedValue=MixId(code)??"";}}
        finally{updatingChoices=false;}
    }
    private void RefreshOutputChoices(){
        if(outputPicker is null)return;
        var choices=new List<SoundChoice>{new("",T("系统默认输出","System default output"))};
        if(audio is not null){
            try{choices.AddRange(audio.OutputDevices().Select(d=>new SoundChoice(d.Id,d.Name)));}
            catch(System.Runtime.InteropServices.COMException){/* A device may disappear during enumeration. */}
        }
        if(settings.OutputDeviceId is {} selected && !choices.Any(d=>d.Id==selected))
            choices.Add(new(selected,(settings.OutputDeviceName??T("已选设备","Selected device"))+T("（未连接）"," (disconnected)")));
        updatingOutputs=true;
        try{outputPicker.ItemsSource=choices;outputPicker.SelectedValue=settings.OutputDeviceId??"";}
        finally{updatingOutputs=false;}
        RefreshSoundSettings();
    }
    private void RefreshSoundSettings(){
        int count=MixKeys.Count(code=>MixId(code)!=null);
        string summary=count>0?T($"已单独设置 {count} 个键位",$"{count} customized"):T("跟随当前音色","Follow current sound");
        if(mixSection is not null)mixSection.Header=T("混搭音色","Mix sounds")+"  ·  "+summary;
        string output=audio?.UsingFallback==true?T("暂用系统默认输出","Using system default")
            :settings.OutputDeviceName??T("系统默认输出","System default output");
        if(soundSettingsSection is not null)soundSettingsSection.Header=T("声音设置","Sound settings")+
            (soundSettingsExpanded?"":"  ·  "+(count>0?summary:T("混搭音色","Mix sounds"))+"  ·  "+output);
        if(outputStatus is not null){
            bool fallback=audio?.UsingFallback==true;
            outputStatus.Visibility=fallback?Visibility.Visible:Visibility.Collapsed;
            outputStatus.Text=T("已选设备离线，暂用系统默认输出。重新连接后将自动切回。","Your chosen device is offline. KeyWoo will switch back automatically when it reconnects.");
        }
        bool supported=ReleaseKey() is not null;
        if(releaseControls is not null)releaseControls.Visibility=supported?Visibility.Visible:Visibility.Collapsed;
        if(releaseHelp is not null)releaseHelp.Visibility=!supported&&soundBank is not null?Visibility.Visible:Visibility.Collapsed;
        if(mixShortcut is not null)mixShortcut.Visibility=!supported&&!mixExpanded?Visibility.Visible:Visibility.Collapsed;
        if(releaseValue is not null)releaseValue.Text=settings.ReleaseGain.ToString("P0");
    }
}
