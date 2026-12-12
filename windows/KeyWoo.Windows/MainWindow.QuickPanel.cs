using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;
using KeyWoo.Core;

namespace KeyWoo.Windows;

public sealed partial class MainWindow {
    private Window? quickPanel;
    private TextBlock? quickStats;
    private Border? quickPresetIcon;
    private Button? quickMute,quickPin,quickLibrary;
    private ComboBox? quickFavorites;
    private bool updatingQuickFavorites;
    private long quickStatsRevision=-1;
    private DateOnly quickStatsDay;
    private void OpenWorkspacePage(int index) {
        if(quickPanel is {Topmost:false})quickPanel.Hide();
        if(tabs is not null)tabs.SelectedIndex=index;
        Show();WindowState=WindowState.Normal;Activate();
    }
    private void OpenSoundLibrary() {
        browsedSoundCategory=CatalogCategory.Recorded;
        soundQuery="";
        if(catalogSearch is not null)catalogSearch.Clear();
        refreshSoundCatalog?.Invoke();
        OpenWorkspacePage(0);
        catalogSearch?.BringIntoView();catalogSearch?.Focus();
    }
    private void ShowQuickPanel() {
        if(closing)return;
        if(quickPanel is null)BuildQuickPanel();
        if(quickPanel!.IsVisible){quickPanel.Activate();return;}
        quickPanel.Show();RefreshQuickPanel();
        if(!verificationOnly&&(!settings.QuickPanelPinned||!panelPositioned))PositionQuickPanel();
        quickPanel.Activate();
    }
    internal Window ShowVerificationPanel(){
        if(!verificationOnly)throw new InvalidOperationException("Only available in the isolated interface verifier.");
        ShowQuickPanel();return quickPanel!;
    }
    private bool panelPositioned;
    [StructLayout(LayoutKind.Sequential)]
    private struct PanelRect {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]private static extern bool GetWindowRect(IntPtr hwnd,out PanelRect rect);
    [DllImport("user32.dll")]private static extern bool SetWindowPos(IntPtr hwnd,IntPtr insertAfter,int x,int y,int width,int height,uint flags);
    private void PositionQuickPanel() {
        if(quickPanel is null)return;
        var anchor=Forms.Cursor.Position;
        bool saved=settings.QuickPanelPinned&&settings.QuickPanelX.HasValue&&settings.QuickPanelY.HasValue;
        if(saved)anchor=new System.Drawing.Point(settings.QuickPanelX!.Value,settings.QuickPanelY!.Value);
        var area=Forms.Screen.FromPoint(anchor).WorkingArea;
        var handle=new WindowInteropHelper(quickPanel).Handle;
        if(handle==IntPtr.Zero)return;
        const uint moveOnly=0x0015;
        SetWindowPos(handle,IntPtr.Zero,Math.Clamp(anchor.X,area.Left,area.Right-1),Math.Clamp(anchor.Y,area.Top,area.Bottom-1),0,0,moveOnly);
        if(GetWindowRect(handle,out var rect)){
            int right=Math.Max(area.Left,area.Right-(rect.Right-rect.Left)-12);
            int bottom=Math.Max(area.Top,area.Bottom-(rect.Bottom-rect.Top)-12);
            SetWindowPos(handle,IntPtr.Zero,saved?Math.Clamp(anchor.X,area.Left,right):right,
                saved?Math.Clamp(anchor.Y,area.Top,bottom):bottom,0,0,moveOnly);
        }
        panelPositioned=true;
    }
    private void SavePanelPosition(){
        if(quickPanel is null||!settings.QuickPanelPinned)return;
        if(GetWindowRect(new WindowInteropHelper(quickPanel).Handle,out var rect)){
            settings.QuickPanelX=rect.Left;settings.QuickPanelY=rect.Top;SaveSoon();
        }
    }
    private void HideQuickPanel(){
        if(quickPanel is null)return;
        if(settings.QuickPanelPinned){settings.QuickPanelPinned=false;quickPanel.Topmost=false;SaveSoon();}
        quickPanel.Hide();
    }
    private void BuildQuickPanel() {
        var panel=new Window {
            Title=T("键舞小面板","KeyWoo quick panel"),Width=330,SizeToContent=SizeToContent.Height,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
            Topmost=settings.QuickPanelPinned,Background=Brush("CardBrush"),Foreground=Brush("TextBrush")
        };
        quickPanel=panel;
        InterfaceStyles.Apply(panel);
        var body=Panel();
        var top=new DockPanel();
        var close=MakeButton("",(_,_)=>HideQuickPanel());
        SetActionIcon(close, Glyph.Close, T("收起小面板","Hide quick panel"));
        AutomationProperties.SetAutomationId(close,"quick-panel-hide");
        close.ToolTip=T("收起小面板","Hide quick panel");AutomationProperties.SetName(close,(string)close.ToolTip);
        DockPanel.SetDock(close,Dock.Right);top.Children.Add(close);
        quickPin=MakeButton("",(_,_)=>{
            settings.QuickPanelPinned=!settings.QuickPanelPinned;
            panel.Topmost=settings.QuickPanelPinned;SavePanelPosition();SaveSoon();RefreshQuickPanel();
        });
        AutomationProperties.SetAutomationId(quickPin,"quick-panel-pin");
        DockPanel.SetDock(quickPin,Dock.Right);top.Children.Add(quickPin);
        var title=Text(T("键舞","KeyWoo"),18);title.FontWeight=FontWeights.SemiBold;title.VerticalAlignment=VerticalAlignment.Center;
        title.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==MouseButtonState.Pressed){panel.DragMove();SavePanelPosition();}};
        top.Children.Add(title);body.Children.Add(top);
        var soundRow=new DockPanel{Margin=new Thickness(0,12,0,0)};
        quickMute=MakeButton("",(_,_)=>ToggleSoundMute());
        AutomationProperties.SetAutomationId(quickMute,"quick-panel-mute");
        DockPanel.SetDock(quickMute,Dock.Right);soundRow.Children.Add(quickMute);
        quickFavorites=SoundPicker(T("收藏音色","Favorite sounds"),"quick-panel-favorites",double.NaN);
        quickFavorites.SelectionChanged+=async(_,_)=>{
            if(updatingQuickFavorites||quickFavorites.SelectedValue is not string id||id.Length==0)return;
            SelectKeyboardSound(id);await PreviewKey(0);
        };
        quickLibrary=MakeButton(T("去音色库收藏","Find favorite sounds"),(_,_)=>OpenSoundLibrary());
        AutomationProperties.SetAutomationId(quickLibrary,"quick-panel-library");
        quickPresetIcon = new Border { Width = 22, Margin = new Thickness(0, 0, 6, 0), IsHitTestVisible = false };
        DockPanel.SetDock(quickPresetIcon, Dock.Left);
        soundRow.Children.Add(quickPresetIcon);
        var selection=new Grid();selection.Children.Add(quickFavorites);selection.Children.Add(quickLibrary);
        soundRow.Children.Add(selection);body.Children.Add(soundRow);
        var media=new UniformGrid {Rows=1,Columns=3,Margin=new Thickness(0,10,0,0)};
        foreach(var (caption,key) in new[]{(T("上一首","Previous"),0xB1),(T("播放 / 暂停","Play / pause"),0xB3),(T("下一首","Next"),0xB0)}) {
            var control=MakeButton(caption,(_,_)=>{
                if(!sessionLocked&&!powerSuspended&&!KeyboardHook.SendMediaKey(key)){
                    quickStats!.Text=T("Windows 未接受媒体指令。","Windows did not accept the media command.");
                }
            });
            SetActionIcon(control, key switch { 0xB1 => Glyph.Previous, 0xB0 => Glyph.Next, _ => Glyph.PlayPause }, caption);
            AutomationProperties.SetAutomationId(control,"quick-panel-media-"+key);
            control.Padding=new Thickness(3,5,3,5);control.Margin=new Thickness(1,0,1,0);media.Children.Add(control);
        }
        body.Children.Add(media);
        var stats=MakeButton("",(_,_)=>OpenWorkspacePage(1));stats.Margin=new Thickness(0,10,0,0);
        quickStats=Text("",12,true);AutomationProperties.SetAutomationId(quickStats,"quick-panel-today");stats.Content=quickStats;body.Children.Add(stats);
        body.Margin=new Thickness(14);panel.Content=new Border{Child=body,BorderBrush=Brush("LineBrush"),BorderThickness=new Thickness(1)};
        panel.Deactivated+=(_,_)=>{if(!panel.Topmost&&!closing)panel.Hide();};
        panel.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape&&!quickFavorites.IsDropDownOpen){HideQuickPanel();e.Handled=true;}};
        panel.Closing+=(_,e)=>{if(!closing&&!rebuildingQuick){e.Cancel=true;HideQuickPanel();}};
        panel.IsVisibleChanged+=(_,_)=>{if(panel.IsVisible)RefreshQuickPanel();};
    }
    private void RefreshQuickPanel() {
        if(quickPanel?.IsVisible!=true||quickFavorites is null||quickMute is null||quickPin is null||quickLibrary is null)return;
        if (quickPresetIcon is not null) UpdatePresetIcon(quickPresetIcon, settings.Preset, 18);
        SetActionIcon(quickPin, settings.QuickPanelPinned ? Glyph.PinFilled : Glyph.Pin, settings.QuickPanelPinned ? T("取消固定","Unpin") : T("固定","Pin"));
        SetActionIcon(quickMute, SoundMuted ? Glyph.Muted : Glyph.Speaker, SoundMuted ? T("恢复声音","Unmute") : T("静音","Mute"));
        var options=OrderedPresets().Where(p=>IsSoundFavorite(p.Id)).Select(p=>new SoundChoice(p.Id,PresetName(p))).ToList();
        bool any=options.Count!=0;
        if(any && !options.Any(s=>s.Id==settings.Preset))
            options.Insert(0,new("",T("选择收藏音色","Choose a favorite")));
        updatingQuickFavorites=true;
        try{
            quickFavorites.ItemsSource=options;
            quickFavorites.SelectedValue=IsSoundFavorite(settings.Preset)?settings.Preset:"";
            quickFavorites.Visibility=any?Visibility.Visible:Visibility.Collapsed;
            quickLibrary.Visibility=any?Visibility.Collapsed:Visibility.Visible;
        }finally{updatingQuickFavorites=false;}
        UpdateQuickStats(force:true);
    }
    private void UpdateQuickStats(bool force=false) {
        if(quickPanel?.IsVisible!=true||quickStats is null)return;
        var now=DateTimeOffset.Now;var day=DateOnly.FromDateTime(now.LocalDateTime);
        long rev=statistics.Revision;
        if(!force&&quickStatsRevision==rev&&day==quickStatsDay)return;
        if(!force&&quickStatsUpdatedAt.AddSeconds(1)>now&&day==quickStatsDay)return;
        quickStatsUpdatedAt=now;quickStatsRevision=rev;quickStatsDay=day;
        var from=StatisticsStore.StartOfRecentDays(now,1,TimeZoneInfo.Local);
        var summary=statistics.Snapshot(from,now);
        quickStats.Text=T($"今日  {summary.Total:N0} 次  ·  活跃 {summary.ActiveMinutes} 分钟",$"Today  {summary.Total:N0} keys  ·  {summary.ActiveMinutes} active min");
    }
    private DateTimeOffset quickStatsUpdatedAt;
    private bool rebuildingQuick;
    private void RebuildQuickPanel() {
        if(quickPanel is null)return;
        bool visible=quickPanel.IsVisible;
        (double Left,double Top) position=(quickPanel.Left,quickPanel.Top);
        rebuildingQuick=true;
        try{quickPanel.Close();}finally{rebuildingQuick=false;}
        quickPanel=null;
        if(visible){BuildQuickPanel();quickPanel!.Left=position.Left;quickPanel.Top=position.Top;quickPanel.Show();RefreshQuickPanel();}
    }
}
