using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using KeyWoo.Core;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
namespace KeyWoo.Windows;

public sealed partial class MainWindow : Window {
    private readonly Settings settings;
    private readonly StatisticsStore statistics;
    private readonly KeyboardHook hook=new();
    private readonly KeyBurstOverlay keyBurst=new();
    private readonly SystemAudioRhythm systemAudio=new();
    private bool powerSuspended;
    private TextBlock? systemAudioStatus;
    private Button? systemAudioRetry;
    private readonly ConcurrentQueue<(PhysicalKey Key,DateTimeOffset At)> presses=new();
    private readonly DispatcherTimer updateTimer,saveTimer;
    private readonly Forms.NotifyIcon tray=new();
    private System.Drawing.Icon? trayIcon;
    private readonly Dictionary<string,Button> presetButtons=[];
    private readonly Dictionary<int,Button> keyButtons=[];
    private readonly Dictionary<int,DateTimeOffset> highlights=[];
    private AudioOutput? audio;
    private SampleBank? soundBank;
    private Action? refreshSoundCatalog;
    private CancellationTokenSource? preview;
    private bool enabled=true,building,closing,started,hookReady,sessionLocked;
    private readonly bool verificationOnly;
    private int queuedPresses,flushing;
    private long droppedCounts;
    private DateTimeOffset lastFlush=DateTimeOffset.MinValue;
    private TabControl? tabs;
    private string? currentError;
    private string? audioError;
    private TextBlock status=new(),error=new();
    private Button pause=new();
    private readonly List<Button> soundPreviewButtons=[];
    private readonly Dictionary<int,Button> navigationButtons=[];
    private readonly Dictionary<int,ScrollViewer> pageScrollers=[];
    private TextBlock? pageTitle,mappingFeedback,mappingState;
    private Button? removeRule,editRule,saveRule,cancelRule;
    private InputRule? editingRule;
    private Border? errorNotice;
    private Button? keyBurstPreview;
    private CheckBox? desktopEnabled;
    private TextBlock? desktopStatus;
    private readonly Dictionary<string,Button> desktopStyleButtons=[];
    private CheckBox mappingCheck=new();
    private DataGrid ruleGrid=new();
    private readonly StatisticsPresentation statisticsPresentation=new();
    private StatisticsPanel? statisticsPanel;
    private ComboBox sourceKey=new(),targetKey=new();
    private readonly Dictionary<KeyModifiers,CheckBox> sourceModifiers=[],targetModifiers=[];
    private TextBox? practice;
    private bool Chinese=>settings.Language=="zh"||(settings.Language=="system"&&CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="zh");
    private string T(string zh,string en)=>Chinese?zh:en;
    private Brush Brush(string key)=>(Brush)System.Windows.Application.Current.Resources[key];
    public MainWindow():this(null,null,null) { }
    internal MainWindow(Settings? verificationSettings,StatisticsStore? verificationStatistics,SampleBank? verificationBank) {
        verificationOnly=verificationSettings is not null;
        string? loadError=null;
        settings=verificationSettings??Settings.Load(out loadError);
        enabled=!settings.Paused;
        soundBank=verificationBank;
        systemAudio.StateChanged+=UpdateSystemAudioState;
        statistics=verificationStatistics??new(Path.Combine(Settings.DataDirectory,"statistics.json"));
        Width=1050;Height=780;MinWidth=820;MinHeight=650;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        hook.Pressed+=(key,at)=>{if(Interlocked.Increment(ref queuedPresses)<=8192)presses.Enqueue((key,at));else {Interlocked.Decrement(ref queuedPresses);Interlocked.Increment(ref droppedCounts);}};
        hook.Sound+=(key,down)=>{
            audio?.Mixer.Physical(key,down);
            if(down)keyBurst.Enqueue(key);
        };
        hook.Failed+=message=>Dispatcher.InvokeAsync(()=>{settings.MappingEnabled=false;mappingCheck.IsChecked=false;ShowError(message);SaveSoon();});
        updateTimer=new DispatcherTimer(TimeSpan.FromMilliseconds(100),DispatcherPriority.Background,(_,_)=>Refresh(),Dispatcher);
        saveTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(450)};
        saveTimer.Tick+=async(_,_)=>{saveTimer.Stop();try{await settings.SaveAsync();}catch(Exception ex){ShowError(ex.Message);}};
        if(verificationOnly)updateTimer.Stop();
        Build();
        if(verificationOnly)return;
        SetupTray();
        if(loadError is not null||statistics.Error is not null)ShowError(loadError??statistics.Error!);
        Loaded+=async(_,_)=>{if(!started){started=true;await StartAsync();if(settings.QuickPanelPinned&&!closing)ShowQuickPanel();}};
        Closing+=(_,e)=>{if(!closing){e.Cancel=true;Hide();}};
        SystemEvents.SessionSwitch+=SessionChanged;
        SystemEvents.PowerModeChanged+=PowerChanged;
        SystemEvents.UserPreferenceChanged+=PreferencesChanged;
        System.Windows.Application.Current.SessionEnding+=(_,_)=>ExitNow();
    }
    private async Task StartAsync() {
        status.Text=T("正在加载录音…","Loading recordings…");
        try {
            var bank=await Task.Run(()=>new SampleBank(Path.Combine(AppContext.BaseDirectory,"Assets","KeyboardSounds")));
            if(closing)return;
            soundBank=bank;
            if(!bank.Packs.ContainsKey(settings.Preset))settings.Preset=SampleBank.DefaultPreset;
            refreshSoundCatalog?.Invoke();
            ConnectSoundOutput();
        } catch(Exception ex){ShowAudioError(ex.Message);}
        if(closing)return;
        try {
            await hook.StartAsync(enabled&&!sessionLocked&&!powerSuspended);
            if(closing){hook.Dispose();return;}
            hookReady=true;
            if(sessionLocked||powerSuspended)await hook.SuspendSessionAsync();else await ConfigureHook();
            UpdatePause();
        }
        catch(Exception ex){enabled=false;audio?.Mixer.Reset();ShowError(T("全局输入启动失败：","Global input could not start: ")+ex.Message);UpdatePause();}
    }
    private TextBlock Text(string content,double size=14,bool muted=false)=>new(){Text=content,FontSize=size,Foreground=Brush(muted?"MutedBrush":"TextBrush"),TextWrapping=TextWrapping.Wrap};
    private StackPanel Panel()=>new(){Margin=new Thickness(0)};
    private Button MakeButton(string title,RoutedEventHandler click) {var b=new Button{Content=title};b.Click+=click;return b;}
    private Border Card(UIElement child)=>new(){Child=child,Background=Brush("CardBrush"),BorderBrush=Brush("LineBrush"),BorderThickness=new Thickness(1),Padding=new Thickness(18),CornerRadius=new CornerRadius(12),Margin=new Thickness(0,0,0,16)};
    private Button Help(string message) {
        var button=MakeButton("ⓘ",(_,_)=>MessageBox.Show(this,message,T("详细说明","Details"),MessageBoxButton.OK,MessageBoxImage.Information));
        button.ToolTip=message;button.Padding=new Thickness(5,1,5,1);button.Margin=new Thickness(6,0,0,0);button.MinWidth=26;
        AutomationProperties.SetName(button,T("详细说明","Details"));return button;
    }
    private DockPanel SectionTitle(string title,string? detail=null) {
        var row=new DockPanel{Margin=new Thickness(0,0,0,12)};
        if(detail is not null){var help=Help(detail);DockPanel.SetDock(help,Dock.Right);row.Children.Add(help);}
        var label=Text(title,15);label.FontWeight=FontWeights.SemiBold;row.Children.Add(label);return row;
    }
    // Match macOS for A/B comparison and the 96 BPM Street Beat demonstration.
    private static readonly (int Time,int[] Keys)[] RecordingPreview =
        [(0,[0]),(140,[1]),(280,[2]),(540,[49]),(850,[36]),(1150,[51])];
    private static readonly (int Time,int[] Keys)[] StreetBeatPreview =
        [(0,[49,0]),(177,[0]),(313,[0]),(489,[0]),(625,[36,56,0]),(802,[0]),(938,[49,0]),(1114,[51]),
         (1250,[49,0]),(1427,[0]),(1563,[0]),(1739,[0]),(1875,[36,56,0]),(2052,[0]),(2188,[48])];

    private Task PreviewSequence()=>PlayPreview(audio?.Mixer.Style==SampleBank.StreetBeatPreset?StreetBeatPreview:RecordingPreview);
    private Task PreviewKey(int code)=>PlayPreview([(0,[code])],Environment.TickCount);
    private async Task PlayPreview((int Time,int[] Keys)[] pattern,int take=0) {
        if(!CanPreviewSound||audio is not { } output)return;
        preview?.Cancel();preview?.Dispose();preview=new CancellationTokenSource();var token=preview.Token;
        var mixer=output.Mixer;
        int generation=mixer.CancelPreview();
        var clock=System.Diagnostics.Stopwatch.StartNew();
        try {
            foreach(var (time,keys) in pattern) {
                await Task.Delay((int)Math.Max(0,time-clock.ElapsedMilliseconds),token);
                if(token.IsCancellationRequested||!mixer.IsPreviewCurrent(generation))return;
                foreach(int key in keys) {
                    mixer.Preview(key,true,take,generation);
                    // The mixer applies the same minimum 70 ms release delay to previews.
                    mixer.Preview(key,false,take,generation);
                }
                take++;
            }
        } catch(OperationCanceledException){}
    }
    private UIElement Statistics() => statisticsPanel=new StatisticsPanel(statistics,Chinese,statisticsPresentation,ShowError);
    private async Task ConfigureHook(){if(!hookReady||closing||sessionLocked||powerSuspended)return;try{await hook.ConfigureAsync(enabled,settings.MappingEnabled,settings.Rules.ToArray());}catch(Exception ex){ShowError(ex.Message);}}
    private void Refresh() {
        int budget=1024;
        while(budget-->0&&presses.TryDequeue(out var item)){Interlocked.Decrement(ref queuedPresses);statistics.Record(item.Key,item.At);highlights[item.Key.Id]=DateTimeOffset.UtcNow;}
        foreach(var (id,button) in keyButtons)button.BorderBrush=Brush(highlights.TryGetValue(id,out var at)&&(DateTimeOffset.UtcNow-at).TotalSeconds<.16?"AccentBrush":"LineBrush");
        if((DateTimeOffset.UtcNow-lastFlush).TotalSeconds>=1.5&&Interlocked.CompareExchange(ref flushing,1,0)==0) {
            lastFlush=DateTimeOffset.UtcNow;_=Task.Run(async()=>{try{await statistics.FlushAsync();}finally{Interlocked.Exchange(ref flushing,0);}});
        }
        if(Interlocked.Read(ref droppedCounts)>0)ShowError(T("输入事件过多，部分次数未保存。","The input queue overflowed; some counts were not saved."));
        if(IsVisible&&tabs?.SelectedIndex==1)statisticsPanel?.RefreshIfNeeded();
        UpdateQuickStats();
        if(statistics.Error is not null)ShowError(statistics.Error);
    }
    private async void ToggleEnabled(){
        if(sessionLocked||powerSuspended)return;
        enabled=!enabled;
        settings.Paused=!enabled;
        SaveSoon();
        preview?.Cancel();
        ApplyPlaybackState();
        UpdatePause();
        await ConfigureHook();
    }
    private void UpdatePause(){
        SetActionIcon(pause, enabled ? Glyph.Pause : Glyph.Play, enabled ? T("全部暂停","Pause all") : T("继续运行","Resume"), showLabel: true);
        status.Text=sessionLocked?T("锁屏时暂停","Paused while locked"):!enabled?T("已暂停","Paused"):hookReady?T("所有应用 · 已连接","All apps · Connected"):T("正在连接键盘…","Connecting keyboard…");
        UpdateSoundSummary();UpdateMappingState();UpdateKeyBurst();RefreshQuickPanel();
    }
    private void UpdateKeyBurst(){
        bool suspended=!enabled||sessionLocked||powerSuspended||closing;
        keyBurst.SetSuspended(suspended);
        keyBurst.Configure(settings.KeyBurstEnabled,settings.KeyBurstFlashes,settings.KeyBurstIntensity,settings.KeyBurstBrightness,settings.DesktopStyle);
        UpdateDesktopControls();
        systemAudio.SetEnabled(started&&!suspended&&settings.KeyBurstEnabled&&settings.DesktopStyle=="edgeGlow"&&settings.FollowSystemAudio);
        if(keyBurstPreview is not null)keyBurstPreview.IsEnabled=!suspended;
    }
    private void SaveSoon(){if(verificationOnly)return;saveTimer.Stop();saveTimer.Start();}
    internal void RebuildVerification(){if(!verificationOnly)throw new InvalidOperationException("This operation is only available to the isolated UI verifier.");Build();}
    internal void DisposeVerification(){if(!verificationOnly)throw new InvalidOperationException("This operation is only available to the isolated UI verifier.");closing=true;quickPanel?.Close();updateTimer.Stop();saveTimer.Stop();preview?.Cancel();systemAudio.StateChanged-=UpdateSystemAudioState;systemAudio.Dispose();keyBurst.Dispose();hook.Dispose();tray.Dispose();Close();}
    private void ShowError(string message){currentError=message;error.Text=message;if(errorNotice is not null)errorNotice.Visibility=Visibility.Visible;}
    private void ShowAudioError(string message){audioError=T("声音连接中断：","Audio disconnected: ")+message;ShowError(audioError);UpdateSoundSummary();}
    private void ClearAudioError(){if(audioError is not null&&currentError==audioError){currentError=null;error.Text="";if(errorNotice is not null)errorNotice.Visibility=Visibility.Collapsed;}audioError=null;UpdateSoundSummary();}
    private void OpenFile(string path){try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true});}catch(Exception ex){ShowError(ex.Message);}}
    private void SetupTray() {
        tray.Text=Chinese?"键舞":"KeyWoo";
        trayIcon??=Environment.ProcessPath is string exe?System.Drawing.Icon.ExtractAssociatedIcon(exe):null;
        tray.Icon=trayIcon??System.Drawing.SystemIcons.Application;tray.Visible=true;
        tray.MouseClick-=TrayClick;tray.MouseClick+=TrayClick;
        tray.DoubleClick-=TrayOpen;tray.DoubleClick+=TrayOpen;
        tray.ContextMenuStrip?.Dispose();
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add(T("打开键舞","Open KeyWoo"),null,(_,_)=>Dispatcher.InvokeAsync(()=>{Show();WindowState=WindowState.Normal;Activate();}));
        menu.Items.Add(T("小面板","Quick panel"),null,(_,_)=>Dispatcher.InvokeAsync(ShowQuickPanel));
        menu.Items.Add(T("暂停 / 继续","Pause / resume"),null,(_,_)=>Dispatcher.InvokeAsync(ToggleEnabled));
        AddFavoriteSoundsTrayMenu(menu);
        menu.Items.Add(T("退出","Quit"),null,(_,_)=>Dispatcher.InvokeAsync(ExitNow));
        tray.ContextMenuStrip=menu;
    }
    private void TrayOpen(object? sender,EventArgs e){if(quickPanel?.Topmost!=true)quickPanel?.Hide();Show();WindowState=WindowState.Normal;Activate();}
    private void TrayClick(object? sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)ShowQuickPanel();}
    private void SessionChanged(object sender,SessionSwitchEventArgs e)=>Dispatcher.InvokeAsync(async ()=>{
        if(closing||e.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock))return;
        sessionLocked=e.Reason==SessionSwitchReason.SessionLock;
        await UpdateSystemSuspension();
    });
    private void PowerChanged(object sender,PowerModeChangedEventArgs e)=>Dispatcher.InvokeAsync(async ()=>{
        if(closing||e.Mode is not (PowerModes.Suspend or PowerModes.Resume))return;
        powerSuspended=e.Mode==PowerModes.Suspend;
        await UpdateSystemSuspension();
        if(!powerSuspended&&!sessionLocked&&soundBank is not null)RetryAudio();
    });
    private async Task UpdateSystemSuspension(){
        preview?.Cancel();
        ApplyPlaybackState();
        UpdatePause();
        if(!hookReady)return;
        if(sessionLocked||powerSuspended)await hook.SuspendSessionAsync();else await ConfigureHook();
    }
    private void PreferencesChanged(object sender,UserPreferenceChangedEventArgs e){if(settings.Appearance=="system")Dispatcher.InvokeAsync(Build);}
    private void ExitNow() {
        if(closing)return;closing=true;quickPanel?.Close();preview?.Cancel();updateTimer.Stop();saveTimer.Stop();
        systemAudio.StateChanged-=UpdateSystemAudioState;systemAudio.Dispose();keyBurst.Dispose();hook.Dispose();audio?.Dispose();
        while(presses.TryDequeue(out var item))statistics.Record(item.Key,item.At);
        try{statistics.FlushAsync().GetAwaiter().GetResult();settings.SaveAsync().GetAwaiter().GetResult();}catch{}
        SystemEvents.SessionSwitch-=SessionChanged;SystemEvents.PowerModeChanged-=PowerChanged;SystemEvents.UserPreferenceChanged-=PreferencesChanged;tray.Visible=false;tray.Dispose();trayIcon?.Dispose();System.Windows.Application.Current.Shutdown();
    }
}
