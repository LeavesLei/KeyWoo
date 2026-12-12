using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using KeyWoo.Core;
using Microsoft.Win32;

namespace KeyWoo.Windows;

internal sealed class StatisticsPresentation {
    internal string Period = "today";
    internal string Section = "trend";
    private bool openedCustomRange;
    internal int ActivityDays = 7;
    internal DateOnly? ActivityDay;
    internal DateTimeOffset From = DateTime.Today;
    internal DateTimeOffset To = DateTimeOffset.Now;
    internal string Search = "";
    internal bool ShowUnused;
    internal int? SelectedKey;
    internal bool ShowFullDayTrend, ShowFullDayActivity;
    internal bool SelectPeriod(string selection, DateTimeOffset now, TimeZoneInfo zone) {
        bool initialize = selection == "custom" && Period != selection && !openedCustomRange;
        if (initialize) {
            var (start, end, _) = Range(now,zone);
            long minute = TimeSpan.TicksPerMinute;
            long first = start.UtcTicks - start.UtcTicks % minute;
            long last = end.UtcTicks - end.UtcTicks % minute;
            if (last == first || last < end.UtcTicks) last += minute;
            From = TimeZoneInfo.ConvertTime(new DateTimeOffset(first, TimeSpan.Zero), zone);
            To = TimeZoneInfo.ConvertTime(new DateTimeOffset(last, TimeSpan.Zero), zone);
            openedCustomRange = true;
        }
        Period = selection;
        return initialize;
    }
    internal (DateTimeOffset From,DateTimeOffset To,StatisticsInterval Interval) Range(DateTimeOffset now,TimeZoneInfo zone) => Period switch {
        "hour" => (now.AddHours(-1),now,StatisticsInterval.FiveMinutes),
        "week" => (StatisticsStore.StartOfRecentDays(now,7,zone),now,StatisticsInterval.Day),
        "month" => (StatisticsStore.StartOfRecentDays(now,30,zone),now,StatisticsInterval.Day),
        "custom" => (From,To,StatisticsInterval.Auto),
        _ => (StatisticsStore.StartOfRecentDays(now,1,zone),now,StatisticsInterval.Hour)
    };
}

/// <summary>The statistics screen reads minute aggregates only and refreshes at most once per second.</summary>
internal sealed class StatisticsPanel : StackPanel {
    private readonly StatisticsStore store;
    private readonly bool chinese;
    private readonly StatisticsPresentation state;
    private readonly Action<string> showError;
    private readonly StackPanel content = new();
    private readonly StackPanel keyDetails = new();
    private readonly StackPanel series = new(), activityView = new();
    private readonly DockPanel periodHeader = new();
    private readonly Dictionary<string,Button> sectionButtons = [];
    private readonly WrapPanel ranges = new();
    private readonly WrapPanel custom = new();
    private readonly TextBlock rangeCaption = new(), comparisonCaption = new(), inspector = new(), trendInspector = new();
    private readonly UniformGrid metrics = new();
    private readonly Grid keyboard = new();
    private readonly WrapPanel legend = new();
    private readonly StackPanel ranking = new();
    private readonly StatisticsTrendView trend;
    private readonly StatisticsTrendView dailyActivity, hourlyActivity;
    private readonly TextBlock dailyInspector, hourlyInspector, trendDisplayedInterval, hourlyDisplayedInterval;
    private readonly ComboBox activityDay;
    private readonly Dictionary<int, Button> activityButtons = [];
    private (long Revision, DateOnly Today, long EndMinute, TimeZoneInfo Zone, int Days)? dailyRefresh;
    private IReadOnlyList<StatisticsDailyActivity> dailyValues = [];
    private IReadOnlyList<StatisticsTrendBucket> hourlyValues = [];
    private DateOnly? hourlyDate;
    private bool updatingActivityDays;
    private readonly Dictionary<int,Button> keyButtons = [];
    private readonly Dictionary<string,Button> periodButtons = [];
    private readonly DatePicker fromDate, toDate;
    private readonly TextBox fromTime, toTime;
    private readonly TextBox search;
    private readonly CheckBox unused;
    private readonly ComboBox trendDayDisplay;
    private StatisticsSnapshot? snapshot;
    private DateTimeOffset refreshed = DateTimeOffset.MinValue;
    private int? hoveredKey;
    private bool building;
    private readonly record struct KeyboardKey(int Id, string Label, double Width = 1);
    private sealed record DayOption(DateOnly Day, string Label);
    private static readonly KeyboardKey[][] Rows = [
        [new(0x29,"`"),new(0x02,"1"),new(0x03,"2"),new(0x04,"3"),new(0x05,"4"),new(0x06,"5"),new(0x07,"6"),new(0x08,"7"),new(0x09,"8"),new(0x0a,"9"),new(0x0b,"0"),new(0x0c,"−"),new(0x0d,"="),new(0x0e,"⌫",1.8)],
        [new(0x0f,"Tab",1.4),new(0x10,"Q"),new(0x11,"W"),new(0x12,"E"),new(0x13,"R"),new(0x14,"T"),new(0x15,"Y"),new(0x16,"U"),new(0x17,"I"),new(0x18,"O"),new(0x19,"P"),new(0x1a,"["),new(0x1b,"]"),new(0x2b,"\\",1.4)],
        [new(0x3a,"Caps",1.7),new(0x1e,"A"),new(0x1f,"S"),new(0x20,"D"),new(0x21,"F"),new(0x22,"G"),new(0x23,"H"),new(0x24,"J"),new(0x25,"K"),new(0x26,"L"),new(0x27,";"),new(0x28,"'"),new(0x1c,"Enter",2.1)],
        [new(0x2a,"Shift",2.2),new(0x2c,"Z"),new(0x2d,"X"),new(0x2e,"C"),new(0x2f,"V"),new(0x30,"B"),new(0x31,"N"),new(0x32,"M"),new(0x33,","),new(0x34,"."),new(0x35,"/"),new(0x36,"Shift",2.6)],
        [new(0x1d,"Ctrl",1.3),new(0x15b,"Win",1.3),new(0x38,"Alt",1.3),new(0x39,"Space",6.3),new(0x138,"Alt",1.3),new(0x15c,"Win",1.3),new(0x15d,"Menu",1.3),new(0x11d,"Ctrl",1.3)]
    ];

    internal StatisticsPanel(StatisticsStore store, bool chinese, StatisticsPresentation state, Action<string> showError) {
        this.store = store; this.chinese = chinese; this.state = state; this.showError = showError;
        building = true;
        Margin = new(0,0,8,0);
        Background=Brush("PageBrush");
        AutomationProperties.SetAutomationId(this,"statistics-panel");
        var sections = new WrapPanel { Margin = new(0,0,0,14) };
        foreach (var (section, zh, en) in new[] {("trend","打字趋势","Typing trend"), ("keys","按键分布","Key distribution"), ("activity","活跃分钟","Active minutes")}) {
            var button = Button(T(zh,en), () => { state.Section = section; RefreshIfNeeded(true); });
            AutomationProperties.SetAutomationId(button,"statistics-section-"+section);
            sectionButtons.Add(section,button);
            sections.Children.Add(button);
        }
        Children.Add(sections);
        var top = periodHeader;
        top.Margin = new(0,0,0,10);
        var export = Button(T("导出 CSV","Export CSV"), Export);
        DockPanel.SetDock(export,Dock.Right); top.Children.Add(export);
        foreach (var (id,zh,en) in new[] {("today","今天","Today"),("hour","近一小时","Past hour"),("week","近七天","Past week"),("month","近 30 天","Past 30 days"),("custom","自定义","Custom")}) {
            string selection = id;
            var button = Button(T(zh,en),()=>SelectPeriod(selection));
            AutomationProperties.SetAutomationId(button,"statistics-period-"+id);
            periodButtons[id] = button; ranges.Children.Add(button);
        }
        top.Children.Add(ranges); Children.Add(top);
        fromDate = new() { SelectedDate = state.From.LocalDateTime.Date, Width = 138 };
        toDate = new() { SelectedDate = state.To.LocalDateTime.Date, Width = 138 };
        fromTime = TimeBox(state.From.LocalDateTime); toTime = TimeBox(state.To.LocalDateTime);
        foreach (UIElement control in new UIElement[] { Text(T("从","From"),12,true),fromDate,fromTime,Text(T("至","To"),12,true),toDate,toTime,Button(T("更新","Apply"),ApplyCustom) }) {
            if (control is FrameworkElement element) element.Margin = new(0,0,8,0);
            custom.Children.Add(control);
        }
        custom.Margin = new(0,0,0,10); Children.Add(custom);
        rangeCaption.Foreground = Brush("MutedBrush"); rangeCaption.FontSize = 12;
        rangeCaption.TextWrapping = TextWrapping.Wrap;
        rangeCaption.Margin = new(0,0,0,12); Children.Add(rangeCaption);
        Children.Add(content);
        var overview = new StackPanel();
        string comparisonHelp = T(
            "今天与昨天的同时段相比。近 7 天和近 30 天与前一段相同天数相比，并对齐最后一天的本机时间。近一小时和自定义范围与紧邻的等长时段相比。只比较已记录的按键。对比时段若开始于最早记录的分钟之前，会显示历史记录不足。",
            "Today is compared with yesterday through the same local time. The 7- and 30-day ranges use the same number of preceding days, aligned to the local time on the final day. Past hour and custom ranges use the immediately preceding period of equal length. Comparisons use recorded presses. A comparison is unavailable if it starts before the earliest recorded minute.");
        var help = Button("ⓘ", () => MessageBox.Show(Window.GetWindow(this), comparisonHelp,
            T("统计对比", "Statistics comparison"), MessageBoxButton.OK, MessageBoxImage.Information));
        help.Padding = new(6,1,6,1);
        help.ToolTip = comparisonHelp;
        AutomationProperties.SetName(help, T("查看统计对比说明", "How statistics are compared"));
        overview.Children.Add(Heading(T("概览", "Overview"), help));
        metrics.Columns = 4;
        overview.Children.Add(metrics);
        comparisonCaption.FontSize = 11;
        comparisonCaption.Foreground = Brush("MutedBrush");
        comparisonCaption.TextWrapping = TextWrapping.Wrap;
        comparisonCaption.Margin = new(0,10,0,0);
        AutomationProperties.SetAutomationId(comparisonCaption, "statistics-comparison-period");
        overview.Children.Add(comparisonCaption);
        content.Children.Add(Card(overview));

        var heat = new StackPanel();
        heat.Children.Add(Heading(T("按键分布","Keyboard heatmap"),T("悬停查看次数，点击固定选择","Hover for details · Click to pin")));
        for (int index = 0; index < Rows.Length; index++) {
            keyboard.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var row = new Grid(); Grid.SetRow(row,index);
            for (int column = 0; column < Rows[index].Length; column++) {
                var key = Rows[index][column]; row.ColumnDefinitions.Add(new() { Width = new(key.Width,GridUnitType.Star) });
                var cap = Button(key.Label,()=>{state.SelectedKey=key.Id;RefreshHeatmap();RefreshRanking();});
                cap.Padding = new(0); cap.Margin = new(2); cap.MinWidth = 0; cap.Height = 40;
                cap.FontSize = key.Label.Length > 3 ? 10 : 12; cap.HorizontalContentAlignment = HorizontalAlignment.Center;
                AutomationProperties.SetAutomationId(cap,"statistics-key-"+key.Id);
                ToolTipService.SetInitialShowDelay(cap,80); ToolTipService.SetShowDuration(cap,30000);
                cap.MouseEnter += (_,_)=>{hoveredKey=key.Id;UpdateInspector();};
                cap.MouseLeave += (_,_)=>{hoveredKey=null;UpdateInspector();};
                cap.GotKeyboardFocus += (_,_)=>{hoveredKey=key.Id;UpdateInspector();};
                cap.LostKeyboardFocus += (_,_)=>{hoveredKey=null;UpdateInspector();};
                keyButtons[key.Id]=cap; Grid.SetColumn(cap,column); row.Children.Add(cap);
            }
            keyboard.Children.Add(row);
        }
        heat.Children.Add(keyboard);
        inspector.Margin = new(2,12,0,12); inspector.FontSize=13; inspector.Foreground=Brush("TextBrush");
        AutomationProperties.SetAutomationId(inspector,"statistics-key-detail"); heat.Children.Add(inspector);
        heat.Children.Add(legend);

        var activity = new StackPanel();
        trendDayDisplay = DayDisplayPicker(state.ShowFullDayTrend, "statistics-trend-day-display", fullDay => {
            state.ShowFullDayTrend = fullDay;
            RefreshTrend();
        });
        activity.Children.Add(Heading(T("打字趋势","Typing activity"), trendDayDisplay));
        trend = new StatisticsTrendView(chinese) { Height = 192 };
        trend.Hovered += bucket => {
            trendInspector.Text = bucket is null ? TrendDescription() :
                $"{IntervalLabel(bucket.Start,bucket.End)}   ·   {Number(bucket.Count)} {T("次","presses")}";
        };
        AutomationProperties.SetAutomationId(trend,"statistics-activity");
        activity.Children.Add(trend);
        trendInspector.Foreground=Brush("MutedBrush"); trendInspector.FontSize=12; trendInspector.TextWrapping=TextWrapping.Wrap;
        trendDisplayedInterval = DisplayedIntervalLabel("statistics-trend-displayed-interval");
        activity.Children.Add(ChartFooter(trendInspector, trendDisplayedInterval));
        series.Children.Add(Card(activity));
        content.Children.Add(series);

        var daily = new StackPanel();
        activityDay = new() { DisplayMemberPath = nameof(DayOption.Label), MinWidth = 136 };
        var dayRanges = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (int days in new[] { 7, 30 }) {
            var button = Button(T($"{days} 天", $"{days} days"), () => {
                state.ActivityDays = days;
                RefreshActiveMinutes(DateTimeOffset.Now);
            });
            AutomationProperties.SetAutomationId(button, $"statistics-active-{days}-days");
            activityButtons[days] = button;
            dayRanges.Children.Add(button);
        }
        daily.Children.Add(Heading(T("每日活跃分钟", "Daily active minutes"), dayRanges));
        dailyActivity = new(chinese) { Height = 192, Cursor = Cursors.Hand };
        AutomationProperties.SetAutomationId(dailyActivity, "statistics-daily-active-minutes");
        daily.Children.Add(dailyActivity);
        dailyInspector = Text(DailyDescription(), 12, true);
        dailyInspector.Margin = new(0,4,0,0);
        AutomationProperties.SetAutomationId(dailyInspector, "statistics-daily-active-detail");
        daily.Children.Add(dailyInspector);
        dailyActivity.DailyHovered += value => dailyInspector.Text = value is null
            ? DailyDescription() : $"{ActivityDate(value.Day)}   ·   {Number(value.ActiveMinutes)} {T("分钟", "min")}";
        dailyActivity.DailySelected += value => {
            activityDay.SelectedItem = activityDay.Items.Cast<DayOption>().FirstOrDefault(option => option.Day == value.Day);
        };
        var hourly = new StackPanel();
        AutomationProperties.SetName(activityDay, T("选择日期", "Select date"));
        AutomationProperties.SetAutomationId(activityDay, "statistics-active-date");
        var hourlyDayDisplay = DayDisplayPicker(state.ShowFullDayActivity, "statistics-hourly-day-display", fullDay => {
            state.ShowFullDayActivity = fullDay;
            RenderHourlyActivity();
        });
        var hourlyControls = new StackPanel { Orientation = Orientation.Horizontal };
        hourlyDayDisplay.Margin = new(0, 0, 8, 0);
        hourlyControls.Children.Add(hourlyDayDisplay);
        hourlyControls.Children.Add(activityDay);
        hourly.Children.Add(Heading(T("每小时活跃分钟", "Hourly active minutes"), hourlyControls));
        hourlyActivity = new(chinese) { Height = 192 };
        AutomationProperties.SetAutomationId(hourlyActivity, "statistics-hourly-active-minutes");
        hourly.Children.Add(hourlyActivity);
        hourlyInspector = Text(HourlyDescription(), 12, true);
        AutomationProperties.SetAutomationId(hourlyInspector, "statistics-hourly-active-detail");
        hourlyDisplayedInterval = DisplayedIntervalLabel("statistics-hourly-displayed-interval");
        hourly.Children.Add(ChartFooter(hourlyInspector, hourlyDisplayedInterval));
        hourlyActivity.Hovered += bucket => hourlyInspector.Text = bucket is null
            ? HourlyDescription() : $"{IntervalLabel(bucket.Start, bucket.End)}   ·   {Number(bucket.Count)} {T("分钟", "min")}";
        activityDay.SelectionChanged += (_, _) => {
            if (updatingActivityDays || activityDay.SelectedItem is not DayOption option) return;
            state.ActivityDay = option.Day == dailyValues[^1].Day ? null : option.Day;
            RefreshHourlyActivity(DateTimeOffset.Now);
        };
        daily.Children.Add(new Border { Height = 1, Background = Brush("LineBrush"), Margin = new(0,16,0,16) });
        daily.Children.Add(hourly);
        activityView.Children.Add(Card(daily));
        Children.Add(activityView);
        keyDetails.Children.Add(Card(heat));

        var details = new StackPanel();
        details.Children.Add(Heading(T("按键次数","Key counts"),T("按次数排序，点击与键盘联动","Sorted by count · Click to select")));
        var filters = new DockPanel { Margin = new(0,10,0,12) };
        unused = new() { Content=T("显示未使用的键","Include unused keys"), IsChecked=state.ShowUnused, VerticalAlignment=VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(unused,"statistics-include-unused");
        DockPanel.SetDock(unused,Dock.Right); filters.Children.Add(unused);
        search = new() { Text=state.Search, MinWidth=150, MaxWidth=260, HorizontalAlignment=HorizontalAlignment.Left, Padding=new(9,6,9,6), ToolTip=T("按键名称，例如 Space、Shift、A","Find a key, such as Space, Shift or A") };
        AutomationProperties.SetName(search,T("搜索按键","Search keys")); AutomationProperties.SetAutomationId(search,"statistics-key-search");
        var searchField=new Grid {MaxWidth=260,HorizontalAlignment=HorizontalAlignment.Left};
        var searchHint=Text(T("搜索按键","Search keys"),12,true);searchHint.Margin=new(10,0,0,0);searchHint.IsHitTestVisible=false;
        searchField.Children.Add(search);searchField.Children.Add(searchHint);
        searchHint.Visibility=string.IsNullOrEmpty(search.Text)?Visibility.Visible:Visibility.Collapsed;
        search.TextChanged+=(_,_)=>searchHint.Visibility=string.IsNullOrEmpty(search.Text)?Visibility.Visible:Visibility.Collapsed;
        filters.Children.Add(searchField); details.Children.Add(filters); details.Children.Add(ranking);
        keyDetails.Children.Add(Card(details));
        content.Children.Add(keyDetails);
        AutomationProperties.SetAutomationId(ranking,"statistics-ranking");
        search.TextChanged += (_,_)=>{state.Search=search.Text;RefreshRanking();};
        unused.Checked += (_,_)=>{state.ShowUnused=true;RefreshRanking();};
        unused.Unchecked += (_,_)=>{state.ShowUnused=false;RefreshRanking();};
        building = false; RefreshIfNeeded(true);
    }

    private void SelectPeriod(string period) {
        if (state.SelectPeriod(period,DateTimeOffset.Now,TimeZoneInfo.Local)) {
            fromDate.SelectedDate = state.From.LocalDateTime.Date;
            toDate.SelectedDate = state.To.LocalDateTime.Date;
            fromTime.Text = state.From.LocalDateTime.ToString("HH:mm",CultureInfo.InvariantCulture);
            toTime.Text = state.To.LocalDateTime.ToString("HH:mm",CultureInfo.InvariantCulture);
        }
        RefreshIfNeeded(true);
    }

    internal void RefreshIfNeeded(bool force = false) {
        if (building) return;
        var now = DateTimeOffset.Now;
        if (!force && (now-refreshed).TotalSeconds < 1) return;
        refreshed = now;
        bool minutes = state.Section == "activity";
        if (force) {
            foreach (var (id,button) in sectionButtons) SetRangeSelection(button, id == state.Section);
            periodHeader.Visibility = rangeCaption.Visibility = minutes ? Visibility.Collapsed : Visibility.Visible;
            custom.Visibility = !minutes && state.Period == "custom" ? Visibility.Visible : Visibility.Collapsed;
            activityView.Visibility = minutes ? Visibility.Visible : Visibility.Collapsed;
            if (minutes) content.Visibility = Visibility.Collapsed;
        }
        if (minutes) {
            RefreshActiveMinutes(now);
            return;
        }
        var (from,to,interval) = state.Range(now,TimeZoneInfo.Local);
        if (!force && snapshot is not null && snapshot.Revision==store.Revision &&
            snapshot.From.ToUnixTimeSeconds()==(long)Math.Floor(from.ToUnixTimeMilliseconds()/60000d)*60 &&
            snapshot.To.ToUnixTimeSeconds()==(long)Math.Ceiling(to.ToUnixTimeMilliseconds()/60000d)*60) return;
        custom.Visibility = state.Period == "custom" ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (id,button) in periodButtons) SetRangeSelection(button, id == state.Period);
        if (to<=from) {
            rangeCaption.Text=T("结束时间需要晚于开始时间。","Choose an end after the start.");
            content.Visibility=Visibility.Collapsed; keyDetails.Visibility=Visibility.Collapsed; snapshot=null; return;
        }
        content.Visibility=Visibility.Visible;
        keyDetails.Visibility=state.Section=="keys"?Visibility.Visible:Visibility.Collapsed;
        series.Visibility=state.Section=="trend"?Visibility.Visible:Visibility.Collapsed;
        snapshot=store.Snapshot(from,to,TimeZoneInfo.Local,interval);
        rangeCaption.Text=$"{IntervalLabel(snapshot.From,snapshot.To)}   ·   {T("本机时间","Local time")}";
        int? daysBack = state.Period switch { "today" => 1, "week" => 7, "month" => 30, _ => null };
        RefreshMetrics(snapshot, store.ComparePrevious(from, to, daysBack));
        if (state.Section == "keys") { RefreshHeatmap(); RefreshRanking(); }
        else RefreshTrend();
    }

    private ComboBox DayDisplayPicker(bool showFullDay, string identifier, Action<bool> select) {
        var picker = new ComboBox {
            ItemsSource = new[] { T("活动时段", "Active hours"), T("全天", "Full day") },
            SelectedIndex = showFullDay ? 1 : 0,
            MinWidth = 106, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = T("活动时段收起首尾连续空白，留出相邻小时供参考。全天从午夜显示到该日最后可统计的分钟。",
                "Active hours focuses on typing with nearby hours for context. Full day starts at midnight and shows all available hours.")
        };
        AutomationProperties.SetName(picker, T("图表显示范围", "Chart time range"));
        AutomationProperties.SetAutomationId(picker, identifier);
        picker.SelectionChanged += (_, _) => select(picker.SelectedIndex == 1);
        return picker;
    }

    private TextBlock DisplayedIntervalLabel(string identifier) {
        var label = Text("", 11, true);
        label.Margin = new(10, 0, 0, 0);
        AutomationProperties.SetAutomationId(label, identifier);
        return label;
    }

    private static DockPanel ChartFooter(TextBlock inspector, TextBlock displayedInterval) {
        var footer = new DockPanel { Margin = new(0, 4, 0, 0) };
        DockPanel.SetDock(displayedInterval, Dock.Right);
        footer.Children.Add(displayedInterval);
        footer.Children.Add(inspector);
        return footer;
    }

    private string DisplayedInterval(IReadOnlyList<StatisticsTrendBucket> buckets) {
        if (buckets.Count == 0) return "";
        var zone = TimeZoneInfo.Local;
        var start = TimeZoneInfo.ConvertTime(buckets[0].Start, zone);
        var end = TimeZoneInfo.ConvertTime(buckets[^1].End, zone);
        string from = start.ToString("t", CultureInfo.CurrentCulture);
        string to = end.Date != start.Date && end.TimeOfDay == TimeSpan.Zero
            ? T("午夜", "Midnight") : end.ToString("t", CultureInfo.CurrentCulture);
        if (start.Offset != end.Offset) {
            from += start.ToString(" zzz", CultureInfo.InvariantCulture);
            to += end.ToString(" zzz", CultureInfo.InvariantCulture);
        }
        return T("显示 ", "Showing ") + from + " – " + to;
    }

    private void RefreshTrend() {
        if (snapshot is null) return;
        bool isToday = state.Period == "today";
        trendDayDisplay.Visibility = isToday ? Visibility.Visible : Visibility.Collapsed;
        var values = snapshot.Trend.ToArray();
        if (isToday && !state.ShowFullDayTrend)
            values = values[StatisticsChartFocus.Range(values.Select(value => value.Count).ToArray())];
        trend.SetData(values);
        trendDisplayedInterval.Text = isToday && trend.HasActivity ? DisplayedInterval(values) : "";
        trendInspector.Text = trend.HasActivity ? TrendDescription() : "";
    }

    private void RefreshActiveMinutes(DateTimeOffset now) {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        long endMinute = (now.UtcTicks + TimeSpan.TicksPerMinute - 1) / TimeSpan.TicksPerMinute;
        var next = (store.Revision, today, endMinute, TimeZoneInfo.Local, state.ActivityDays);
        if (dailyRefresh == next) return;
        dailyRefresh = next;
        var values = store.DailyActivity(now, state.ActivityDays);
        if (!dailyValues.SequenceEqual(values)) {
            bool datesChanged = dailyValues.Count != values.Count || dailyValues[^1].Day != values[^1].Day;
            dailyValues = values;
            dailyActivity.SetDailyData(values);
            dailyInspector.Text = dailyActivity.HasActivity ? DailyDescription() : "";
            if (datesChanged) UpdateActivityDays(today);
        }
        foreach (var (days, button) in activityButtons) SetRangeSelection(button, days == state.ActivityDays);
        RefreshHourlyActivity(now);
    }
    private void SetRangeSelection(Button button, bool selected) {
        button.BorderBrush = Brush(selected ? "AccentBrush" : "LineBrush");
        AutomationProperties.SetItemStatus(button, selected ? T("已选择", "Selected") : "");
    }
    private void UpdateActivityDays(DateOnly today) {
        if (state.ActivityDay is DateOnly selected && !dailyValues.Any(value => value.Day == selected))
            state.ActivityDay = null;
        updatingActivityDays = true;
        var options = dailyValues.Reverse().Select(value => new DayOption(value.Day,
            value.Day == today ? T("今天", "Today") : ActivityDate(value.Day))).ToArray();
        activityDay.ItemsSource = options;
        activityDay.SelectedItem = options.First(option => option.Day == (state.ActivityDay ?? today));
        updatingActivityDays = false;
    }
    private void RefreshHourlyActivity(DateTimeOffset now) {
        var day = state.ActivityDay ?? DateOnly.FromDateTime(now.LocalDateTime);
        var values = store.HourlyActivity(day, now);
        if (day == hourlyDate && hourlyValues.SequenceEqual(values)) return;
        hourlyDate = day;
        hourlyValues = values;
        RenderHourlyActivity();
    }
    private void RenderHourlyActivity() {
        var values = hourlyValues.ToArray();
        if (!state.ShowFullDayActivity)
            values = values[StatisticsChartFocus.Range(values.Select(value => value.Count).ToArray())];
        hourlyActivity.SetData(values, labelIntervalStart: true);
        hourlyDisplayedInterval.Text = hourlyActivity.HasActivity ? DisplayedInterval(values) : "";
        hourlyInspector.Text = hourlyActivity.HasActivity ? HourlyDescription() : "";
    }
    private string ActivityDate(DateOnly day) => day.ToString(T("yyyy/M/d", "MMM d, yyyy"), CultureInfo.GetCultureInfo(T("zh-CN", "en-US")));
    private string DailyDescription() => T("有按键记录的分钟计为活跃。点击日期查看每小时明细。",
        "A minute with a recorded press counts as active. Click a day to see its hourly detail.");
    private string HourlyDescription() => T("悬停查看该小时的活跃分钟。", "Hover to see the active minutes in an hour.");
    private void ApplyCustom() {
        if (fromDate.SelectedDate is not DateTime first || toDate.SelectedDate is not DateTime last ||
            !TimeOnly.TryParseExact(fromTime.Text.Trim(),["H:mm","HH:mm"],CultureInfo.InvariantCulture,DateTimeStyles.None,out var fromClock) ||
            !TimeOnly.TryParseExact(toTime.Text.Trim(),["H:mm","HH:mm"],CultureInfo.InvariantCulture,DateTimeStyles.None,out var toClock)) {
            showError(T("请输入有效时间，例如 09:30。","Enter a valid time, such as 09:30.")); return;
        }
        DateTime from=first.Date+fromClock.ToTimeSpan(), to=last.Date+toClock.ToTimeSpan();
        if (TimeZoneInfo.Local.IsInvalidTime(from)||TimeZoneInfo.Local.IsInvalidTime(to)) {
            showError(T("所选时间处于夏令时跳转，请选择其他时间。","This local time was skipped by daylight saving. Choose another time.")); return;
        }
        // Retain which occurrence of a repeated local minute was originally selected.
        if (from != state.From.LocalDateTime) state.From = new DateTimeOffset(DateTime.SpecifyKind(from, DateTimeKind.Local));
        if (to != state.To.LocalDateTime) state.To = new DateTimeOffset(DateTime.SpecifyKind(to, DateTimeKind.Local));
        RefreshIfNeeded(true);
    }
    private void RefreshMetrics(StatisticsSnapshot current, StatisticsComparison? previous) {
        metrics.Children.Clear();
        comparisonCaption.Text = previous is null ? T("历史记录不足，暂时无法对比", "Not enough recorded history to compare")
            : T("对比时段 ", "Compared with ") + IntervalLabel(previous.From, previous.To);
        AddMetric(T("总敲击","Total presses"), Number(current.Total),
            T($"{current.Counts.Count:N0} 个键", $"{current.Counts.Count:N0} keys used"),
            Delta(current.Total, previous?.Total, T("次", "presses")), "statistics-total-change", primary: true);
        AddMetric(T("活跃分钟","Active minutes"), Number(current.ActiveMinutes), T("有敲击的分钟", "Minutes with a press"),
            Delta(current.ActiveMinutes, previous?.ActiveMinutes, T("分钟", "min")), "statistics-active-change");
        AddMetric(T("每活跃分钟","Per active minute"), current.AveragePerActiveMinute.ToString("0.#", CultureInfo.CurrentCulture), T("次/分钟", "presses/min"));
        AddMetric(T("分钟峰值","Peak minute"), current.PeakMinute is null ? "—" : Number(current.PeakMinuteCount),
            current.PeakMinute is DateTimeOffset at ? Local(at).ToString(Local(at).Year == DateTime.Now.Year ? "M/d HH:mm" : "yyyy/M/d HH:mm") : T("暂无记录", "No activity yet"));
    }
    private (string Text, string Tooltip)? Delta(long current, long? prior, string unit) {
        if (prior is not long previous) return null;
        long difference = current - previous;
        string signedCount = difference.ToString("+#,##0;−#,##0;0", CultureInfo.CurrentCulture);
        string absolute = $"{signedCount} {unit}";
        double ratio = previous == 0 ? 0 : (double)difference / previous;
        string change = difference == 0 ? T("持平", "No change") : Math.Abs(ratio) < .0005 ? absolute
            : (difference > 0 ? "+" : "−") + Math.Abs(ratio).ToString("P1", CultureInfo.CurrentCulture);
        return (change, T("上期 ", "Previous ") + $"{Number(previous)} {unit}   ·   " + T("变化 ", "Change ") + absolute);
    }
    private void AddMetric(string label, string value, string note, (string Text, string Tooltip)? delta = null,
        string? deltaId = null, bool primary = false) {
        var body=new StackPanel{Margin=new(0,0,12,0)};
        body.Children.Add(Text(label,12,true));
        var number = Text(value, 27);
        number.FontWeight = FontWeights.SemiBold;
        number.Margin = new(0,4,0,4);
        if (primary) number.Foreground = Brush("AccentBrush");
        body.Children.Add(number);
        var explanation = Text(note,11,true);
        body.Children.Add(explanation);
        if (delta is { } change) {
            var changeLabel = Text(change.Text, 11, true);
            changeLabel.ToolTip = change.Tooltip;
            changeLabel.Margin = new(0,3,0,0);
            AutomationProperties.SetName(changeLabel, change.Tooltip);
            AutomationProperties.SetAutomationId(changeLabel, deltaId);
            body.Children.Add(changeLabel);
        }
        metrics.Children.Add(body);
    }
    private void RefreshHeatmap() {
        if(snapshot is null)return;
        var scale=new HeatmapScale(snapshot.Counts.FirstOrDefault()?.Count??0);
        foreach(var (id,button) in keyButtons) {
            long count=Count(id);int level=scale.Level(count);
            button.Background=HeatBrush(level);
            button.Foreground=level>=(IsDark?4:5)?new SolidColorBrush(IsDark?Color.FromRgb(20,30,50):Colors.White):Brush("TextBrush");
            button.BorderBrush=Brush(state.SelectedKey==id?"AccentBrush":"LineBrush");
            button.BorderThickness=new(state.SelectedKey==id?2:1);
            string detail=Detail(id);
            button.ToolTip=detail;AutomationProperties.SetName(button,detail);
        }
        legend.Children.Clear();
        var zero=Text(T("0 次","0 presses"),11,true);zero.Margin=new(0,2,12,2);legend.Children.Add(zero);
        foreach(var band in scale.Bands) {
            var item=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(0,2,14,2)};
            item.Children.Add(new Border{Background=HeatBrush(band.Level),Width=12,Height=10,CornerRadius=new(3),Margin=new(0,0,5,0),VerticalAlignment=VerticalAlignment.Center});
            item.Children.Add(Text(band.Minimum==band.Maximum?Number(band.Minimum):$"{Number(band.Minimum)}–{Number(band.Maximum)}",11,true));
            legend.Children.Add(item);
        }
        UpdateInspector();
    }
    private void UpdateInspector() {
        int? id=hoveredKey??state.SelectedKey;
        inspector.Text=id is int key?Detail(key)+(hoveredKey is null?T("  ·  已固定","  ·  Pinned"):""):
            T("将鼠标移到按键上，查看次数与占比。","Point to a key to see its count and share.");
    }
    private string Detail(int id) {
        long count=Count(id); double share=snapshot?.Total>0?(double)count/snapshot.Total:0;
        string label=KeyLabel(id);
        return $"{label}   ·   {Number(count)} {T("次","presses")}   ·   {share:P1}";
    }
    private long Count(int id)=>snapshot?.Counts.FirstOrDefault(row=>row.Key==id)?.Count??0;
    private string KeyLabel(int id)=>snapshot?.Counts.FirstOrDefault(row=>row.Key==id)?.Label??Rows.SelectMany(row=>row).FirstOrDefault(key=>key.Id==id).Label??$"Scan {id:X}";
    private void RefreshRanking() {
        ranking.Children.Clear();if(snapshot is null)return;
        var values=snapshot.Counts.ToDictionary(row=>row.Key);
        if(state.ShowUnused)foreach(var key in Rows.SelectMany(row=>row))values.TryAdd(key.Id,new(key.Id,key.Label,0));
        var rows=values.Values.Where(row=>string.IsNullOrWhiteSpace(state.Search)||row.Label.Contains(state.Search,StringComparison.CurrentCultureIgnoreCase)||KeyLabel(row.Key).Contains(state.Search,StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(row=>row.Count).ThenBy(row=>row.Key).ToArray();
        if(rows.Length==0) {ranking.Children.Add(Text(snapshot.Total==0?T("这段时间还没有记录。","No activity in this period yet."):T("没有匹配的按键。","No matching keys."),13,true));return;}
        long maximum=Math.Max(1,snapshot.Counts.FirstOrDefault()?.Count??0);
        var scale=new HeatmapScale(maximum);
        int rank=0;
        foreach(var row in rows) {
            rank++;
            var line=new Grid();line.ColumnDefinitions.Add(new(){Width=new(28)});line.ColumnDefinitions.Add(new(){Width=new(100)});line.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});line.ColumnDefinitions.Add(new(){Width=new(90)});line.ColumnDefinitions.Add(new(){Width=new(64)});
            void Cell(UIElement element,int column){Grid.SetColumn(element,column);line.Children.Add(element);}
            Cell(Text(rank.ToString("00"),11,true),0);Cell(Text(row.Label,13),1);
            var track=new Grid{Height=7,VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,20,0)};
            track.ColumnDefinitions.Add(new(){Width=new(Math.Max(.000001,(double)row.Count/maximum),GridUnitType.Star)});
            track.ColumnDefinitions.Add(new(){Width=new(Math.Max(.000001,1-(double)row.Count/maximum),GridUnitType.Star)});
            var rail=new Border{Background=Brush("PageBrush"),CornerRadius=new(4)};Grid.SetColumnSpan(rail,2);track.Children.Add(rail);
            if(row.Count>0)track.Children.Add(new Border{Background=HeatBrush(scale.Level(row.Count)),CornerRadius=new(4)});
            Cell(track,2);
            var count=Text(Number(row.Count),13);count.TextAlignment=TextAlignment.Right;Cell(count,3);
            var percent=Text(snapshot.Total>0?((double)row.Count/snapshot.Total).ToString("P1"):"0%",12,true);percent.TextAlignment=TextAlignment.Right;Cell(percent,4);
            var button=Button("",()=>{state.SelectedKey=row.Key;RefreshHeatmap();RefreshRanking();});button.Content=line;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Padding=new(10,10,10,10);button.Margin=new(0,0,0,4);button.BorderThickness=new(0);button.Background=Brush(state.SelectedKey==row.Key?"PageBrush":"CardBrush");button.ToolTip=Detail(row.Key);
            AutomationProperties.SetName(button,Detail(row.Key));AutomationProperties.SetAutomationId(button,"statistics-rank-"+row.Key);ranking.Children.Add(button);
        }
    }
    private string TrendDescription() {
        if(snapshot is null||snapshot.Total==0)return T("这段时间还没有记录。","No activity in this period yet.");
        string interval=snapshot.Interval switch {
            StatisticsInterval.FiveMinutes=>T("每 5 分钟","5-minute buckets"),StatisticsInterval.FifteenMinutes=>T("每 15 分钟","15-minute buckets"),
            StatisticsInterval.Hour=>T("每小时","Hourly"),StatisticsInterval.Day=>T("每天","Daily"),StatisticsInterval.Week=>T("每周","Weekly"),
            StatisticsInterval.Month=>T("每月","Monthly"),_=>T("按年分段","Yearly buckets")};
        return interval+T("  ·  悬停查看该时段次数，首尾可能不足一个完整时段。","  ·  Hover for interval totals. Edge intervals may be partial.");
    }
    private void Export() {
        var(from,to,_)=state.Range(DateTimeOffset.Now,TimeZoneInfo.Local);if(to<=from){showError(T("请输入有效时间段。","Enter a valid time range."));return;}
        var dialog=new SaveFileDialog{FileName="KeyWoo-counts.csv",Filter="CSV|*.csv"};
        if(dialog.ShowDialog(Window.GetWindow(this))==true)try{File.WriteAllText(dialog.FileName,store.Csv(from,to),new System.Text.UTF8Encoding(true));}catch(Exception error){showError(error.Message);}
    }
    private string IntervalLabel(DateTimeOffset from,DateTimeOffset to) {
        var start=TimeZoneInfo.ConvertTime(from,TimeZoneInfo.Local);
        var end=TimeZoneInfo.ConvertTime(to,TimeZoneInfo.Local);
        bool years=start.Year!=DateTime.Now.Year||end.Year!=DateTime.Now.Year||start.Year!=end.Year;
        bool offsets=start.Offset!=end.Offset||TimeZoneInfo.Local.IsAmbiguousTime(start.DateTime)||TimeZoneInfo.Local.IsAmbiguousTime(end.DateTime);
        string format=(years?"yyyy/M/d HH:mm":"M/d HH:mm")+(offsets?" zzz":"");
        return start.ToString(format)+" — "+end.ToString(format);
    }
    private string T(string zh,string en)=>chinese?zh:en;
    private string Number(long value)=>value.ToString("N0",CultureInfo.CurrentCulture);
    private static DateTime Local(DateTimeOffset value)=>value.LocalDateTime;
    private bool IsDark=>((SolidColorBrush)Brush("CardBrush")).Color.R<100;
    private Brush Brush(string key)=>(Brush)System.Windows.Application.Current.Resources[key];
    private Brush HeatBrush(int level) {
        Color background=((SolidColorBrush)Brush("PageBrush")).Color, accent=((SolidColorBrush)Brush("AccentBrush")).Color;
        double fraction=new[]{0d,.12,.28,.48,.72,1}[Math.Clamp(level,0,5)];
        return new SolidColorBrush(Color.FromRgb((byte)(background.R+(accent.R-background.R)*fraction),(byte)(background.G+(accent.G-background.G)*fraction),(byte)(background.B+(accent.B-background.B)*fraction)));
    }
    private TextBlock Text(string text,double size=14,bool muted=false)=>new(){Text=text,FontSize=size,Foreground=Brush(muted?"MutedBrush":"TextBrush"),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    private Button Button(string label,Action action){var button=new Button{Content=label,Margin=new(0,0,6,0),Padding=new(12,7,12,7),HorizontalContentAlignment=HorizontalAlignment.Left};button.Click+=(_,_)=>action();return button;}
    private Border Card(UIElement child)=>new(){Child=child,Background=Brush("CardBrush"),Padding=new(20),CornerRadius=new(12),Margin=new(0,0,0,16)};
    private UIElement Heading(string title,string hint) {
        return Heading(title, Text(hint, 11, true));
    }
    private UIElement Heading(string title, UIElement accessory) {
        var row=new DockPanel{Margin=new(0,0,0,12)};DockPanel.SetDock(accessory,Dock.Right);row.Children.Add(accessory);
        var name=Text(title,15);name.FontWeight=FontWeights.SemiBold;row.Children.Add(name);return row;
    }
    private static TextBox TimeBox(DateTime value)=>new(){Text=value.ToString("HH:mm",CultureInfo.InvariantCulture),Width=72,Padding=new(6),VerticalContentAlignment=VerticalAlignment.Center};
}

internal sealed class StatisticsTrendView(bool chinese) : FrameworkElement {
    private readonly record struct PlotSample(string Label, long Count, double Center, double End);
    private PlotSample[] samples = [];
    private Action<int?>? reportHover;
    private Action<int>? reportSelection;
    private int? hovered;
    internal event Action<StatisticsTrendBucket?>? Hovered;
    internal event Action<StatisticsDailyActivity?>? DailyHovered;
    internal event Action<StatisticsDailyActivity>? DailySelected;
    internal void SetData(IReadOnlyList<StatisticsTrendBucket> values, bool labelIntervalStart = false) {
        if (!values.Any(value => value.Count > 0)) {
            SetSamples([], null);
            return;
        }
        DateTimeOffset start = values[0].Start;
        double span = Math.Max(1, (values[^1].End - start).Ticks);
        double days = (values[^1].End - start).TotalDays;
        string format = days > 365 ? "yyyy" : days > 2 ? "M/d" : "HH:mm";
        var points = values.Select(value => {
            DateTimeOffset center = value.Start.AddTicks((value.End - value.Start).Ticks / 2);
            DateTime date = (labelIntervalStart ? value.Start : center).LocalDateTime;
            return new PlotSample(date.ToString(format), value.Count, (center - start).Ticks / span, (value.End - start).Ticks / span);
        }).ToArray();
        SetSamples(points, index => Hovered?.Invoke(index is int at ? values[at] : null));
    }
    internal void SetDailyData(IReadOnlyList<StatisticsDailyActivity> values) {
        if (!values.Any(value => value.ActiveMinutes > 0)) {
            SetSamples([], null);
            return;
        }
        var points = values.Select((value, index) => new PlotSample(value.Day.ToString("M/d"), value.ActiveMinutes,
            (index + .5) / values.Count, (index + 1d) / values.Count)).ToArray();
        SetSamples(points, index => DailyHovered?.Invoke(index is int at ? values[at] : null),
            index => DailySelected?.Invoke(values[index]));
    }
    internal bool HasActivity => samples.Length > 0;
    private void SetSamples(PlotSample[] points, Action<int?>? onHover, Action<int>? onSelect = null) {
        samples = points;
        reportHover = onHover;
        reportSelection = onSelect;
        hovered = null;
        InvalidateVisual();
    }
    internal StatisticsTrendView() : this(false) { }

    protected override void OnRender(DrawingContext context) {
        base.OnRender(context);
        if (ActualWidth < 100 || ActualHeight < 80) return;
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var resources = System.Windows.Application.Current.Resources;
        var accent = (SolidColorBrush)resources["AccentBrush"];
        var muted = (Brush)resources["MutedBrush"];
        var line = (Brush)resources["LineBrush"];
        double left = 52, right = ActualWidth - 10, top = 12, bottom = ActualHeight - 30;
        double width = right - left, height = bottom - top;
        if (!HasActivity) {
            var message = new FormattedText(chinese ? "这段时间还没有记录" : "No activity in this period",
                CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13,
                muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            context.DrawText(message,new Point((ActualWidth - message.Width) / 2,(ActualHeight - message.Height) / 2));
            return;
        }
        long maximum = samples.Max(sample => sample.Count);
        var scale = AxisScale(maximum);
        for (double tick = 0; tick <= scale.Maximum; tick += scale.Step) {
            double y = bottom - height * tick / scale.Maximum;
            context.DrawLine(new Pen(line, .6), new(left, y), new(right, y));
            Label(context, tick.ToString("N0", CultureInfo.CurrentCulture), new(0, y - 7), muted);
        }
        var points = samples.Select(sample => new Point(left + width * sample.Center, bottom - height * sample.Count / scale.Maximum)).ToArray();
        if (points.Length > 1) {
            var outline = Curve(points, bottom, false);
            var fill = Curve(points, bottom, true);
            Color color = accent.Color;
            var tint = new LinearGradientBrush {
                StartPoint = new(0, 0), EndPoint = new(0, 1),
                GradientStops = [
                    new(Color.FromArgb(38, color.R, color.G, color.B), 0),
                    new(Color.FromArgb(3, color.R, color.G, color.B), 1)
                ]
            };
            context.DrawGeometry(tint, null, fill);
            context.DrawGeometry(null, new Pen(accent, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, outline);
        } else {
            context.DrawEllipse(accent, null, points[0], 3.5, 3.5);
        }
        foreach (int index in new[] {0, samples.Length / 2, samples.Length - 1}.Distinct()) {
            double x = Math.Clamp(points[index].X - 18, left, right - 36);
            Label(context, samples[index].Label, new(x, bottom + 10), muted);
        }
        if (hovered is int selected && selected < points.Length) {
            Point point = points[selected];
            var guide = new Pen(line, 1) { DashStyle = new DashStyle([3, 3], 0) };
            context.DrawLine(guide, new(point.X, top), new(point.X, bottom));
            context.DrawLine(guide, new(left, point.Y), new(right, point.Y));
            context.DrawEllipse(accent, new Pen((Brush)resources["CardBrush"], 2), point, 4.5, 4.5);
        }
    }

    // A monotone cubic never introduces a negative count or rises above either
    // endpoint. Harmonic tangents retain continuous motion between samples.
    private static StreamGeometry Curve(Point[] points, double baseline, bool fill) {
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        path.BeginFigure(fill ? new(points[0].X, baseline) : points[0], fill, fill);
        if (fill) path.LineTo(points[0], true, false);
        var slopes = new double[points.Length - 1];
        for (int index = 0; index < slopes.Length; index++)
            slopes[index] = (points[index + 1].Y - points[index].Y) / (points[index + 1].X - points[index].X);
        var tangents = new double[points.Length];
        tangents[0] = slopes[0];
        tangents[^1] = slopes[^1];
        for (int index = 1; index < tangents.Length - 1; index++)
            tangents[index] = slopes[index - 1] * slopes[index] <= 0 ? 0
                : 2 * slopes[index - 1] * slopes[index] / (slopes[index - 1] + slopes[index]);
        for (int index = 0; index < points.Length - 1; index++) {
            Point from = points[index], to = points[index + 1];
            double step = (to.X - from.X) / 3;
            double lower = Math.Min(from.Y, to.Y), upper = Math.Max(from.Y, to.Y);
            var first = new Point(from.X + step, Math.Clamp(from.Y + tangents[index] * step, lower, upper));
            var second = new Point(to.X - step, Math.Clamp(to.Y - tangents[index + 1] * step, lower, upper));
            path.BezierTo(first, second, to, true, false);
        }
        if (fill) path.LineTo(new(points[^1].X, baseline), true, false);
        return geometry;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        HoverAt(e.GetPosition(this));
    }
    internal void HoverAt(Point position) {
        double width = ActualWidth - 62;
        double x = position.X - 52;
        int? index = null;
        if (width > 0 && samples.Length > 0 && x >= 0 && x <= width) {
            double fraction = x / width;
            index = samples.Length - 1;
            for (int at = 0; at < samples.Length; at++)
                if (fraction < samples[at].End) { index = at; break; }
        }
        if (hovered == index) return;
        hovered = index;
        InvalidateVisual();
        reportHover?.Invoke(index);
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) {
        base.OnMouseLeftButtonUp(e);
        if (reportSelection is null) return;
        SelectAt(e.GetPosition(this));
        e.Handled = hovered is not null;
    }
    internal void SelectAt(Point position) {
        HoverAt(position);
        if (hovered is int selected) reportSelection?.Invoke(selected);
    }
    protected override void OnMouseLeave(MouseEventArgs e) {
        base.OnMouseLeave(e);
        hovered = null;
        InvalidateVisual();
        reportHover?.Invoke(null);
    }
    private void Label(DrawingContext context, string text, Point origin, Brush brush) =>
        context.DrawText(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 10, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip), origin);

    internal static (double Step, double Maximum) AxisScale(long maximum) {
        if (maximum <= 0) return (1, 4);
        double target = Math.Max(1, maximum / 4d);
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(target)));
        double fraction = target / magnitude;
        double step = (fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10) * magnitude;
        return (step, Math.Max(step, Math.Ceiling(maximum / step) * step));
    }
}
