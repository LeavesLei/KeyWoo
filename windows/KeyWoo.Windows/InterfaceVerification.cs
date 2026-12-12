using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KeyWoo.Core;

namespace KeyWoo.Windows;

/// <summary>Paint and exercise the actual workspace without input capture, audio devices or real preferences.</summary>
internal static class InterfaceVerification {
    private static readonly (string Id, string Artwork, string Chinese, string English)[] EffectCards = [
        ("edgeGlow", "GlowArtwork", "底部泛光", "Bottom Glow"), ("energy", "EnergyArtwork", "能量条", "Energy"),
        ("pulse", "PulseArtwork", "脉冲", "Pulse"), ("burst", "BurstArtwork", "键阵爆破", "Key Burst")
    ];
    internal sealed record Result(bool Passed,bool NavigationPassed,bool RuleEditingPassed,bool DraftPreservationPassed,
        bool ThemeAndLanguagePassed,bool PreviewAvailabilityPassed,bool FullRowDisclosurePassed,
        bool VisibleLabelsPassed,bool DarkTextContrastPassed,bool RuleColumnLayoutPassed,bool NarrowLayoutPassed,
        bool EffectsActivationPassed,bool BottomGlowDefaultPassed,bool NewSoundCatalogPassed,int NativeScreenshots);
    internal static Result Run(string report,SampleBank bank) {
        string directory=Path.Combine(Path.GetTempPath(),"KeyWoo-interface-"+Guid.NewGuid().ToString("N"));
        string screenshotDirectory=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!,"tests","interface");
        Directory.CreateDirectory(screenshotDirectory);
        string screenshotBase=Path.Combine(screenshotDirectory,Path.GetFileName(report));
        var store=new StatisticsStore(Path.Combine(directory,"statistics.json"));
        for(int index=0;index<180;index++)store.Record(new PhysicalKey(0x41,0x1e),DateTimeOffset.Now.AddMinutes(-30+index%24));
        var settings=new Settings{Language="zh",Appearance="light",Preset="red",Volume=1,Rules=[new(0x14,KeyModifiers.None,0x1b)]};
        var resources=System.Windows.Application.Current.Resources;
        string[] names=["PageBrush","SidebarBrush","ToolbarBrush","CardBrush","RaisedBrush","SelectedBrush","TextBrush","MutedBrush","LineBrush","AccentBrush","OnAccentBrush"];
        object?[] previous=names.Select(name=>resources.Contains(name)?resources[name]:null).ToArray();
        MainWindow? window=null;int screenshots=0;
        try {
            window=new MainWindow(settings,store,bank);window.Show();Pump();var root=(FrameworkElement)window.Content;Layout(root);
            Require(!Find<Button>(root,"sound-preview").IsEnabled,"Preview must be visibly unavailable before an audio device is connected.");
            foreach(int index in new[]{0,4,2,1,3}) {
                Click(root,"navigation-"+index);Layout(root);
                Require(Find<TextBlock>(root,"workspace-page-title").Text==(index switch{1=>"按键统计",2=>"改键",3=>"偏好设置",4=>"桌面特效",_=>"键盘音效"}),"Navigation must update the workspace heading.");
                VerifyPageLabels(root,index);
                Save(root,Path.ChangeExtension(screenshotBase,$".interface-light-{index}.png"));screenshots++;
            }
            Click(root,"navigation-4");Layout(root);
            Require(FindAll<CheckBox>(root).Count(control=>AutomationProperties.GetAutomationId(control)=="key-burst-enabled")==1,"Desktop effects must have a single configuration home.");
            var edgeGlow=Find<Button>(root,"desktop-style-edgeGlow");
            var followAudio=Find<CheckBox>(root,"rhythm-follow-audio");
            Require(settings.DesktopStyle=="edgeGlow"&&AutomationProperties.GetItemStatus(edgeGlow)=="已选择"&&
                Find<CheckBox>(root,"key-burst-enabled").IsChecked==false&&followAudio.IsVisible&&followAudio.IsChecked==false,
                "Fresh settings must select Bottom Glow and leave visual effects and audio capture opt-in.");
            var effectDetails=Find<Expander>(root,"effects-more-options");
            VerifyDisclosure(effectDetails);
            Layout(root);
            Require(Find<CheckBox>(root,"key-burst-flashes").IsVisible,"The full-width effects disclosure must reveal the flashes control.");
            effectDetails.IsExpanded=false;
            Click(root,"desktop-style-edgeGlow");Layout(root);
            Require(settings.KeyBurstEnabled&&settings.DesktopStyle=="edgeGlow"&&Find<CheckBox>(root,"key-burst-enabled").IsChecked==true,"Selecting Bottom Glow must enable the effect, not leave an inert selection.");
            Require(AutomationProperties.GetItemStatus(Find<Button>(root,"desktop-style-edgeGlow"))=="已选择","The chosen effect must have a clear selected state.");
            var effectToggle=Find<CheckBox>(root,"key-burst-enabled");effectToggle.IsChecked=false;effectToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Require(!settings.KeyBurstEnabled,"The desktop effect switch must turn effects off.");
            Click(root,"key-burst-preview");Require(settings.KeyBurstEnabled,"Enable and preview must also enable subsequent keyboard feedback.");
            Click(root,"pause-all");Require(!Find<Button>(root,"key-burst-preview").IsEnabled,"The effect preview must respect the master pause.");
            Click(root,"desktop-style-burst");Layout(root);
            Require(settings.DesktopStyle=="burst"&&!Find<Button>(root,"key-burst-preview").IsEnabled&&!followAudio.IsVisible,
                "Choosing Key Burst while paused must preserve pause and hide the Bottom Glow audio control.");
            Click(root,"pause-all");Require(Find<Button>(root,"key-burst-preview").IsEnabled,"Resuming must restore effect preview availability.");
            foreach (var (style, _, _, _) in EffectCards) {
                Click(root, "desktop-style-" + style);
                Layout(root);
                Require(settings.DesktopStyle == style && settings.KeyBurstEnabled && followAudio.IsVisible == (style == "edgeGlow"),
                    $"Selecting {style} must enable it and show only its own settings.");
                foreach (var option in EffectCards) {
                    var name = AutomationProperties.GetItemStatus(Find<Button>(root, "desktop-style-" + option.Id));
                    Require(name == (style == option.Id ? "已选择" : "未选择"), $"Wrong selection indicator for {option.Id}.");
                }
                Click(root, "key-burst-preview");
                Require(settings.DesktopStyle == style, $"Preview must retain the selected {style}.");
            }
            Click(root,"navigation-0");Layout(root);
            VerifySoundCatalog(root,settings,bank,Path.ChangeExtension(screenshotBase,".interface-light-sound-search.png"));screenshots++;
            VerifySoundSettings(window,root,settings);
            VerifyPopup(Find<ComboBox>(root,"recording-version"),Path.ChangeExtension(screenshotBase,".interface-light-recording-menu.png"));screenshots++;
            var practice=Find<TextBox>(root,"practice-input");practice.Text="KeyWoo practice stays local.";
            Find<ComboBox>(root,"sound-category").SelectedIndex=1;
            VerifyDisclosure(Find<Expander>(root,"sound-recording-details"));
            Click(root,"navigation-2");Layout(root);
            Require(!Find<Button>(root,"remapping-delete").IsEnabled&&!Find<Button>(root,"remapping-edit").IsEnabled,"Rule actions must be unavailable until a rule is selected.");
            var templates=Find<Button>(root,"remapping-templates").ContextMenu!;
            var mediaTemplate=templates.Items.OfType<MenuItem>().Single(item=>AutomationProperties.GetAutomationId(item)=="remapping-template-32");
            var originalRules=settings.Rules.ToArray();
            mediaTemplate.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(settings.Rules.SequenceEqual(originalRules) && (int?)Find<ComboBox>(root,"remapping-target").SelectedValue==0xB3
                && Find<Button>(root,"remapping-cancel").Visibility==Visibility.Visible,
                "Selecting the playback template must open a cancellable draft without committing any mapping.");
            Click(root,"remapping-cancel");
            Require(settings.Rules.SequenceEqual(originalRules) && (int?)Find<ComboBox>(root,"remapping-source").SelectedValue==0x14,
                "Cancelling a new template must restore the previous editor and saved rules.");
            mediaTemplate.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Click(root,"remapping-save");
            Require(settings.Rules.Count==originalRules.Length+1 &&
                settings.Rules.Any(rule=>rule.Source==0x20&&rule.Modifiers==(KeyModifiers.Control|KeyModifiers.Alt)&&rule.Target==0xB3),
                "Saving a template must add exactly its selected mapping.");
            mediaTemplate.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(!Find<Button>(root,"remapping-save").IsEnabled,"An existing unchanged template must not offer a duplicate save.");
            Click(root,"remapping-cancel");
            Find<ComboBox>(root,"remapping-source").SelectedValue=0x41;
            Find<ComboBox>(root,"remapping-target").SelectedValue=0x42;
            Find<CheckBox>(root,"source-ctrl").IsChecked=true;
            Click(root,"remapping-save");
            Require(settings.Rules.Any(rule=>rule.Source==0x41&&rule.Target==0x42&&rule.Modifiers==KeyModifiers.Control),"Saving a mapping must use the selected key and modifiers.");
            var rules=Find<DataGrid>(root,"remapping-rules");rules.SelectedIndex=settings.Rules.Count-1;
            Click(root,"remapping-edit");Find<ComboBox>(root,"remapping-target").SelectedValue=0x43;
            Click(root,"remapping-cancel");
            Require(settings.Rules.Any(rule=>rule.Source==0x41&&rule.Target==0x42),"Cancel must leave the saved mapping unchanged.");
            Find<ComboBox>(root,"remapping-source").SelectedValue=0x44;
            Find<CheckBox>(root,"source-shift").IsChecked=true;
            Click(root,"navigation-1");Layout(root);
            Click(root,"statistics-section-keys");Layout(root);
            var keySearch=Find<TextBox>(root,"statistics-key-search");
            Require(keySearch.IsVisible,"Key distribution must expose its search field.");
            keySearch.Text="Space";
            Click(root,"navigation-3");Layout(root);
            Find<ComboBox>(root,"app-language").SelectedValue="en";Pump();root=(FrameworkElement)window.Content;Layout(root);
            Find<ComboBox>(root,"app-appearance").SelectedValue="dark";Pump();root=(FrameworkElement)window.Content;Layout(root);
            Require(Find<TextBox>(root,"practice-input").Text=="KeyWoo practice stays local.","Changing language and appearance must retain the practice draft.");
            Require(Find<ComboBox>(root,"sound-category").SelectedIndex==1,"Changing language and appearance must retain the browsed sound category.");
            Require((int?)Find<ComboBox>(root,"remapping-source").SelectedValue==0x44&&Find<CheckBox>(root,"source-shift").IsChecked==true,"Changing language and appearance must retain the unsaved mapping draft.");
            Require(Find<TextBox>(root,"statistics-key-search").Text=="Space","Changing language and appearance must retain statistics filters.");
            foreach(int index in new[]{0,4,2,1,3}) {
                Click(root,"navigation-"+index);Layout(root);
                Require(Find<TextBlock>(root,"workspace-page-title").Text==(index switch{1=>"Key statistics",2=>"Remapping",3=>"Preferences",4=>"Desktop effects",_=>"Keyboard sounds"}),"English navigation must retain its selected page and translated heading.");
                VerifyPageLabels(root,index);
                if(index==2)VerifyDarkMapping(root);
                if(index==1) {
                    var savedSearch=Find<TextBox>(root,"statistics-key-search");
                    Require(savedSearch.IsVisible && savedSearch.Text=="Space","The selected statistics section and its filter must still be visible after rebuilding the workspace.");
                }
                Save(root,Path.ChangeExtension(screenshotBase,$".interface-dark-{index}.png"));screenshots++;
            }
            Click(root,"navigation-2");Layout(root);VerifyPopup(Find<ComboBox>(root,"remapping-source"),Path.ChangeExtension(screenshotBase,".interface-dark-key-menu.png"));screenshots++;
            Click(root,"navigation-3");Layout(root);
            window.Width=820;window.Height=650;window.UpdateLayout();Pump();root.UpdateLayout();
            Require(root.ActualWidth>=780&&root.ActualWidth<=820&&root.ActualHeight<650,"The narrow preview must use the real resized window client area, not a clipped bitmap.");
            foreach(string id in new[]{"app-language","app-appearance"})RequireReachable(root,Find<FrameworkElement>(root,id));
            var language=Find<ComboBox>(root,"app-language");ScrollAncestor(language)?.ScrollToTop();Pump();root.UpdateLayout();
            SaveActual(root,Path.ChangeExtension(screenshotBase,".interface-dark-narrow.png"));screenshots++;
            Click(root,"navigation-2");Pump();root.UpdateLayout();
            foreach(string id in new[]{"remapping-templates","remapping-source","remapping-target","remapping-save"})
                RequireReachable(root,Find<FrameworkElement>(root,id));
            Click(root,"navigation-1");Pump();root.UpdateLayout();
            RequireReachable(root,Find<TextBox>(root,"statistics-key-search"));
            Click(root,"statistics-section-activity");Pump();root.UpdateLayout();
            RequireReachable(root,Find<ComboBox>(root,"statistics-active-date"));
            Click(root,"navigation-4");Pump();root.UpdateLayout();
            foreach(string id in new[]{"key-burst-preview","desktop-style-edgeGlow","desktop-style-energy","desktop-style-pulse","desktop-style-burst","key-burst-intensity","key-burst-opacity"})RequireReachable(root,Find<FrameworkElement>(root,id));
            Find<Slider>(root,"key-burst-opacity").BringIntoView();Pump();root.UpdateLayout();
            SaveActual(root,Path.ChangeExtension(screenshotBase,".interface-dark-narrow-animation.png"));screenshots++;
            Click(root,"navigation-0");Pump();root.UpdateLayout();
            foreach(string id in new[]{"sound-preview","sound-favorite-current","recording-version","sound-category","sound-catalog-search"})RequireReachable(root,Find<FrameworkElement>(root,id));
            SaveActual(root,Path.ChangeExtension(screenshotBase,".interface-dark-narrow-sounds.png"));screenshots++;
            return new(Passed:true, NavigationPassed:true, RuleEditingPassed:true, DraftPreservationPassed:true,
                ThemeAndLanguagePassed:true, PreviewAvailabilityPassed:true, FullRowDisclosurePassed:true,
                VisibleLabelsPassed:true, DarkTextContrastPassed:true, RuleColumnLayoutPassed:true, NarrowLayoutPassed:true,
                EffectsActivationPassed:true, BottomGlowDefaultPassed:true, NewSoundCatalogPassed:true, NativeScreenshots:screenshots);
        } finally {
            window?.DisposeVerification();
            for(int index=0;index<names.Length;index++)if(previous[index] is object value)resources[names[index]]=value;else resources.Remove(names[index]);
            if(Directory.Exists(directory))Directory.Delete(directory,true);
        }
    }
    private static void VerifySoundCatalog(FrameworkElement root,Settings settings,SampleBank bank,string screenshot) {
        var selectedTitle=Find<TextBlock>(root,"current-sound-title");
        var recording=Find<ComboBox>(root,"recording-version");
        var category=Find<ComboBox>(root,"sound-category");
        Require(category.Items.Count==3&&category.SelectedIndex==0,"Recorded keyboards must remain the default beside fun sounds and favorites.");
        foreach(string id in new[]{"rainy75","whiteFox","unicomp","technicsYellow","laneAlps",
            "gateronRed","cherryClear","kailhBlue","kailhWhite","modelF","hi75Reaper","nuphyRaspberry","uhkSilentPink",
            "keychronK10","hhkbHybrid","leopoldFC980M","appleAlpsOrange"}) {
            var preset=bank.Presets.Single(entry=>entry.Id==id);
            Require(preset.Category==SoundCategory.RecordedKeyboard&&bank.HiFiPacks.ContainsKey(id),$"The catalog must have both recordings for {id}.");
            var button=Find<Button>(root,"preset-"+id);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(settings.Preset==id&&selectedTitle.Text==(preset.TitleZh??preset.Title)&&
                AutomationProperties.GetItemStatus(button)=="已选择"&&recording.IsVisible,
                $"Selecting {id} must update the current sound, selection marker and recording selector.");
            foreach(bool hiFi in new[]{true,false}) {
                recording.SelectedValue=hiFi;
                Require(settings.HiFiEnabled==hiFi&&recording.SelectedValue is bool selected&&selected==hiFi,
                    $"The recording selector must switch playback quality for {id}.");
            }
        }
        var search=Find<TextBox>(root,"sound-catalog-search");
        var showCurrent=Find<Button>(root,"sound-category-current");
        search.Text="whitefox";
        Layout(root);
        Require(PresetControls(root).SequenceEqual(new[]{"preset-whiteFox"}),"Searching by board name must narrow the displayed catalog to WhiteFox.");
        Require(showCurrent.IsVisible,"Searching away from the selected sound must expose the shortcut to it.");
        RequireReachable(root,Find<Button>(root,"preset-whiteFox"));
        Save(root,screenshot);
        Click(root,"preset-whiteFox");Layout(root);
        Click(root,"sound-category-current");Layout(root);
        Require(showCurrent.IsVisible&&search.Text=="whitefox",
            "Locating the selected sound must keep the current search when it already matches.");
        search.Text="No-such-recording";
        Layout(root);
        Require(!PresetControls(root).Any()&&Find<Border>(root,"sound-catalog-empty").IsVisible,
            "An unmatched search must have a visible empty state.");
        Click(root,"sound-search-clear");Layout(root);
        Require(search.Text.Length==0&&PresetControls(root).Contains("preset-rainy75"),"Clearing search must restore the full keyboard catalog.");
        search.Text="mahjong";Layout(root);
        Require(!PresetControls(root).Any()&&Find<Button>(root,"sound-search-other-category").IsVisible,
            "An empty search must offer the other category when it contains a match.");
        Click(root,"sound-search-other-category");Layout(root);
        Require(category.SelectedIndex==1&&search.Text=="mahjong"&&PresetControls(root).Contains("preset-mahjongTiles"),
            "Searching the other category must retain the query and reveal its matches.");
        Click(root,"sound-search-clear");Layout(root);
        category.SelectedIndex=1;Layout(root);
        string[] fun=PresetControls(root).ToArray();
        Require(fun.Contains("preset-mahjongTiles")&&fun.Contains("preset-streetBeat")&&!fun.Contains("preset-rainy75"),
            "The fun catalog must group recorded effects and synthesized sounds.");
        Click(root,"sound-category-current");Layout(root);
        Require(category.SelectedIndex==0&&PresetControls(root).Contains("preset-whiteFox"),"Jumping to the current sound must restore its category.");
        VerifyFavoriteSounds(root,settings,category,search);
        Click(root,"preset-red");
        ScrollAncestor(search)?.ScrollToTop();Pump();Layout(root);
    }

    private static void VerifySoundSettings(MainWindow window,FrameworkElement root,Settings settings){
        var search=Find<TextBox>(root,"sound-catalog-search");
        search.Text="HolyPanda";Layout(root);
        Require(PresetControls(root).SequenceEqual(new[]{"preset-panda"}),"Compact search should find Holy Panda.");
        search.Text="Rainy-75";Layout(root);
        Require(PresetControls(root).SequenceEqual(new[]{"preset-rainy75"}),"Compact search should find Rainy 75.");
        Click(root,"preset-rainy75");search.Clear();Layout(root);
        var section=Find<Expander>(root,"keyboard-sound-settings");section.IsExpanded=true;Layout(root);
        Require(Find<Button>(root,"keyboard-release-open-mix").IsVisible,"A one-shot recording must expose the mix shortcut.");
        Click(root,"keyboard-release-open-mix");Layout(root);
        var mix=Find<Expander>(root,"keyboard-mix-settings");
        var space=Find<ComboBox>(root,"keyboard-mix-49");
        Require(mix.IsExpanded,"The one-shot shortcut must expand the per-key selectors.");
        space.SelectedValue="panda";Layout(root);
        var release=Find<Slider>(root,"keyboard-release-gain");
        Require(release.IsVisible&&settings.SpacePreset=="panda","Mixing Holy Panda onto Space should enable independent release.");
        release.Value=.42;Find<ComboBox>(root,"keyboard-large-key-weight").SelectedValue="light";
        var volume=Find<Slider>(root,"keyboard-volume");
        double before=settings.Volume;volume.Value=0;Click(root,"keyboard-sound-mute");
        Require(Math.Abs(settings.Volume-before)<.000001 && !settings.Muted,"One-click unmute must restore the previous nonzero level.");
        var stored=JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings));
        Require(stored?.SpacePreset=="panda"&&stored.ReleaseGain==.42&&stored.LargeKeyWeight=="light"&&stored.AdaptiveTyping,
            "The sound mix and balance must survive a settings round trip.");
        Click(root,"navigation-1");Click(root,"navigation-0");Layout(root);
        Require(section.IsExpanded&&mix.IsExpanded,"Studio disclosures must survive navigation.");
        var output=Find<ComboBox>(root,"keyboard-output-device");
        Require((string?)output.SelectedValue==""&&output.Items.Count==1,"Without a physical endpoint the verification fixture offers system default.");
        var small=window.ShowVerificationPanel();Pump();var panel=(FrameworkElement)small.Content;panel.UpdateLayout();
        Require(Find<TextBlock>(panel,"quick-panel-today").Text.Contains("今日"),"Quick panel must expose today's statistics.");
        foreach(int key in new[]{0xB0,0xB1,0xB3})Require(Find<Button>(panel,"quick-panel-media-"+key).IsEnabled,"Missing media action.");
        var pin=Find<Button>(panel,"quick-panel-pin");
        pin.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Require(small.Topmost&&settings.QuickPanelPinned,"Pinning must retain the panel above the desktop.");
        Click(panel,"quick-panel-mute");Require(settings.Muted,"Quick mute must share the master mute setting.");
        Click(panel,"quick-panel-mute");Require(!settings.Muted&&settings.Volume==before,"Unmuting must preserve level.");
        var favorites=Find<ComboBox>(panel,"quick-panel-favorites");
        favorites.SelectedValue="whiteFox";Require(settings.Preset=="whiteFox","The tray panel must select a saved favorite.");
        Click(panel,"quick-panel-pin");Click(panel,"quick-panel-hide");
        Require(!small.IsVisible&&!settings.QuickPanelPinned,"Unpinning and hiding must return to the workspace.");
        window.Activate();space.SelectedValue="";release.Value=1;
        Find<ComboBox>(root,"keyboard-large-key-weight").SelectedValue="original";
        mix.IsExpanded=false;section.IsExpanded=false;Click(root,"preset-red");Layout(root);
    }

    private static void VerifyFavoriteSounds(FrameworkElement root, Settings settings, ComboBox category, TextBox search) {
        const string favoriteId = "sound-favorite-current";
        category.SelectedIndex = 2;
        Layout(root);
        Require(!PresetControls(root).Any() && Find<Border>(root, "sound-catalog-empty").IsVisible,
            "The Favorites category must show an empty state for new users.");
        Click(root, favoriteId); Layout(root);
        var favorite = Find<Button>(root, favoriteId);
        Require(settings.Preset == "whiteFox" && settings.FavoriteSoundIds.SequenceEqual(new[] { "whiteFox" }) &&
            PresetControls(root).SequenceEqual(new[] { "preset-whiteFox" }) &&
            AutomationProperties.GetItemStatus(favorite) == "已收藏",
            "Favoriting the current sound must update the open list without changing the playing sound.");

        category.SelectedIndex = 1;
        Layout(root);
        Click(root, "sound-favorite-mahjongTiles");
        Require(settings.Preset == "whiteFox", "Starring an inactive tile must not select it.");
        category.SelectedIndex = 2;
        Layout(root);
        Require(PresetControls(root).ToHashSet().SetEquals(new[] { "preset-whiteFox", "preset-mahjongTiles" }),
            "Favorites must accept both keyboard recordings and fun sounds.");
        var roundTrip = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings));
        Require(roundTrip?.FavoriteSoundIds.SequenceEqual(settings.FavoriteSoundIds) == true &&
            JsonSerializer.Deserialize<Settings>("{}")?.FavoriteSoundIds.Length == 0,
            "Favorites must round-trip with settings and default to empty for older settings.");

        search.Text = "mahjong";
        Layout(root);
        Require(PresetControls(root).SequenceEqual(new[] { "preset-mahjongTiles" }),
            "Search must narrow the Favorites category.");
        Click(root, "sound-category-current"); Layout(root);
        Require(category.SelectedIndex == 2 && search.Text.Length == 0 &&
            PresetControls(root).Contains("preset-whiteFox"),
            "Locating a favorited sound must reveal it inside Favorites.");
        Click(root, "sound-favorite-mahjongTiles"); Layout(root);
        Require(settings.Preset == "whiteFox" && settings.FavoriteSoundIds.SequenceEqual(new[] { "whiteFox" }) &&
            PresetControls(root).SequenceEqual(new[] { "preset-whiteFox" }),
            "Removing a favorite must immediately update the list without changing the playing sound.");
        category.SelectedIndex = 0;
        Layout(root);
    }
    private static IEnumerable<string> PresetControls(DependencyObject root) => FindAll<Button>(root)
        .Where(button=>button.IsVisible)
        .Select(AutomationProperties.GetAutomationId)
        .Where(id=>id.StartsWith("preset-",StringComparison.Ordinal));
    private static void VerifyDisclosure(Expander expander) {
        expander.ApplyTemplate();
        var header=FindVisual<ToggleButton>(expander);
        Require(header is not null&&header.ActualWidth>=expander.ActualWidth-2,"Disclosure headers must use the full available row width.");
        header!.IsChecked=true;
        Require(expander.IsExpanded,"The disclosure toggle must expand its content.");
    }
    private static void RequireReachable(FrameworkElement root,FrameworkElement control) {
        control.BringIntoView();Pump();root.UpdateLayout();
        var bounds=control.TransformToAncestor(root).TransformBounds(new Rect(0,0,control.ActualWidth,control.ActualHeight));
        Require(control.ActualWidth>0&&control.ActualHeight>0&&bounds.Left>=-1&&bounds.Top>=-1&&bounds.Right<=root.ActualWidth+1&&bounds.Bottom<=root.ActualHeight+1,
            $"The narrow-window {AutomationProperties.GetAutomationId(control)} control must fit in the visible client area after scrolling. Bounds={bounds}; root={root.ActualWidth}×{root.ActualHeight}");
    }
    private static ScrollViewer? ScrollAncestor(DependencyObject control) {
        for(DependencyObject? parent=VisualTreeHelper.GetParent(control);parent is not null;parent=VisualTreeHelper.GetParent(parent))if(parent is ScrollViewer scroll)return scroll;return null;
    }
    private static void SaveActual(FrameworkElement root,string file)=>Save(root,file,(int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight));
    private static void VerifyPageLabels(DependencyObject root,int page) {
        if (page == 4) {
            double previousRight = -1;
            bool english = Find<TextBlock>(root, "workspace-page-title").Text == "Desktop effects";
            foreach (var (style, art, zh, en) in EffectCards) {
                var button = Find<Button>(root, "desktop-style-" + style);
                var preview = Visuals<Image>(button).Single();
                Require(preview.Source == button.FindResource(art) && preview.Source is DrawingImage &&
                    preview.IsVisible && preview.ActualHeight >= 60 && AutomationProperties.GetName(button) == (english ? en : zh),
                    $"The {style} card must show its full-size artwork and localized accessible name.");
                double left = button.TranslatePoint(new Point(), (UIElement)root).X;
                Require(left >= previousRight && button.ActualWidth > 0, $"The {style} card must follow its predecessor without overlap.");
                previousRight = left + button.ActualWidth;
            }
        }
        string[] ids=page switch{0=>["recording-version","sound-category"],2=>["remapping-source","remapping-target"],3=>["app-language","app-appearance"],_=>[]};
        foreach(string id in ids) {
            var combo=Find<ComboBox>(root,id);combo.ApplyTemplate();combo.UpdateLayout();
            string expected=combo.SelectedItem?.GetType().GetProperty(combo.DisplayMemberPath)?.GetValue(combo.SelectedItem)?.ToString()??throw new InvalidDataException("Missing display label for "+id);
            string[] visible=Visuals<TextBlock>(combo).Where(text=>text.ActualWidth>0&&text.ActualHeight>0).Select(text=>text.Text).ToArray();
            Require(visible.Contains(expected),$"The visible {id} selection must show '{expected}', not an object's ToString(). Actual: {string.Join(" | ",visible)}");
            Require(!visible.Any(IsObjectDescription),"ComboBox selections must never expose record or key-value debug text.");
        }
    }
    private static void VerifyPopup(ComboBox combo,string file) {
        combo.IsDropDownOpen=true;Pump();combo.UpdateLayout();
        try {
            var popup=(Popup?)combo.Template.FindName("PART_Popup",combo);
            Require(popup?.Child is FrameworkElement,"The actual combo popup must be created.");
            var surface=(FrameworkElement)popup!.Child;surface.UpdateLayout();
            var visible=Visuals<TextBlock>(surface).Where(text=>text.ActualWidth>0&&text.ActualHeight>0&&text.IsVisible).ToArray();
            Require(visible.Length>=2&&!visible.Any(text=>IsObjectDescription(text.Text)),"The open menu must show readable friendly labels, not object descriptions.");
            var expected=combo.SelectedItem?.GetType().GetProperty(combo.DisplayMemberPath)?.GetValue(combo.SelectedItem)?.ToString();
            Require(visible.Any(text=>text.Text==expected),"The selected option must remain readable in the actual open menu.");
            Save(surface,file,Math.Max(1,(int)Math.Ceiling(surface.ActualWidth)),Math.Max(1,(int)Math.Ceiling(surface.ActualHeight)));
        } finally {combo.IsDropDownOpen=false;Pump();}
    }
    private static bool IsObjectDescription(string value)=>value.Contains("KeyOption {")||value.Contains("SoundGroup {")||value.StartsWith("[False,")||value.StartsWith("[True,")||value.StartsWith("[en,")||value.StartsWith("[dark,");
    private static void VerifyDarkMapping(DependencyObject root) {
        var grid=Find<DataGrid>(root,"remapping-rules");grid.UpdateLayout();
        Require(grid.Columns.All(column=>column.ActualWidth>=140),"Mapping columns must have enough width for readable shortcuts.");
        var headers=Visuals<DataGridColumnHeader>(grid).Where(header=>header.Content is string).ToArray();
        Require(headers.Length==2&&headers.All(header=>Light(header.Foreground)),"Both mapping column headers must use readable dark-mode text.");
        foreach(var header in headers)Require(Visuals<TextBlock>(header).Any(text=>Light(text.Foreground)&&text.ActualWidth>20),"Column header text must be visible and have usable width.");
        var cells=Visuals<DataGridCell>(grid).ToArray();
        Require(cells.Length>=2&&cells.All(cell=>Light(cell.Foreground)&&cell.ActualWidth>=140),"Mapping cells must retain text contrast and column width.");
        Require(cells.SelectMany(Visuals<TextBlock>).All(text=>Light(text.Foreground)),"Mapping row labels must inherit the readable foreground.");
        var templates=Find<Button>(root,"remapping-templates");
        templates.BringIntoView();Pump();
        Require(templates.IsVisible && Light(templates.Foreground) &&
            Visuals<TextBlock>(templates).Any(text=>text.Text.Contains("Shortcuts") && Light(text.Foreground) && text.ActualWidth>20),
            "The shortcut menu button must display a readable label in dark mode.");
        var menu=templates.ContextMenu!;
        try {
            templates.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();menu.UpdateLayout();
            var items=menu.Items.OfType<MenuItem>().ToArray();
            Require(menu.IsOpen && menu.ActualWidth>80 && !Light(menu.Background) && items.Length==7 &&
                items.All(item=>item.IsVisible && item.ActualHeight>0 && Light(item.Foreground) && item.Header is string label && label.Contains('→')),
                "Opening Shortcuts must show all seven target combinations with readable text on the dark menu.");
        } finally {menu.IsOpen=false;Pump();}
    }
    private static bool Light(Brush foreground)=>foreground is SolidColorBrush brush&&(.2126*brush.Color.R+.7152*brush.Color.G+.0722*brush.Color.B)>140;
    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject {
        if(root is T match)yield return match;
        for(int index=0;index<VisualTreeHelper.GetChildrenCount(root);index++)foreach(var found in Visuals<T>(VisualTreeHelper.GetChild(root,index)))yield return found;
    }
    private static void Click(DependencyObject root,string id)=>Find<Button>(root,id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Pump(){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);}
    private static void Layout(FrameworkElement root,int width=1050,int height=740){root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();}
    private static void Save(FrameworkElement view,string file,int width=1050,int height=740){var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(view);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using var stream=File.Create(file);png.Save(stream);}
    private static T Find<T>(DependencyObject root,string id) where T:DependencyObject => FindAll<T>(root).FirstOrDefault(value=>AutomationProperties.GetAutomationId(value)==id)??throw new InvalidDataException("Missing interface control "+id);
    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T:DependencyObject {
        if(root is T match)yield return match;
        foreach(object child in LogicalTreeHelper.GetChildren(root))if(child is DependencyObject element)foreach(var found in FindAll<T>(element))yield return found;
    }
    private static T? FindVisual<T>(DependencyObject root) where T:DependencyObject {
        if(root is T match)return match;
        for(int index=0;index<VisualTreeHelper.GetChildrenCount(root);index++){var found=FindVisual<T>(VisualTreeHelper.GetChild(root,index));if(found is not null)return found;}return null;
    }
    private static void Require(bool condition,string message){if(!condition)throw new InvalidDataException(message);}
}
