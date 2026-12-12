using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using KeyWoo.Core;

namespace KeyWoo.Windows;

public sealed partial class MainWindow {
    private InputRule? previousDraft;
    private bool loadingRuleDraft;
    private sealed record KeyOption(int Key,string Name,string Category);
    private sealed record RuleRow(InputRule Rule,string Source,string Target);
    private UIElement Mapping() {
        var panel=Panel();var activation=Panel();
        mappingCheck=new CheckBox{Content=T("启用改键","Enable remapping"),IsChecked=settings.MappingEnabled,FontWeight=FontWeights.SemiBold};
        AutomationProperties.SetAutomationId(mappingCheck,"remapping-enabled");
        mappingCheck.Checked+=async(_,_)=>{if(building)return;settings.MappingEnabled=true;await ConfigureHook();UpdateMappingState();SaveSoon();};
        mappingCheck.Unchecked+=async(_,_)=>{if(building)return;settings.MappingEnabled=false;await ConfigureHook();UpdateMappingState();SaveSoon();};
        var activationHeader=new DockPanel();var help=Help(T("改键在这台电脑上生效。暂停音效与统计时，已启用的映射仍然可用。音效和统计跟随原始物理键。Fn 常由键盘固件处理；可用 Ctrl+Alt 等组合键替代。系统安全快捷键与管理员窗口可能无法改键。","Mappings apply on this PC while KeyWoo is running. Pausing sound and statistics keeps enabled mappings active. Sounds and counts follow the physical key. Fn is often handled by firmware; use a Ctrl+Alt shortcut as an alternative. Secure shortcuts and administrator windows may not be remappable."));
        DockPanel.SetDock(help,Dock.Right);activationHeader.Children.Add(help);activationHeader.Children.Add(mappingCheck);activation.Children.Add(activationHeader);
        mappingState=Text("",12,true);mappingState.Margin=new Thickness(0,5,0,0);activation.Children.Add(mappingState);panel.Children.Add(Card(activation));
        sourceModifiers.Clear();targetModifiers.Clear();
        var editor=Panel();
        var editorHeader=SectionTitle(T("设置映射","Set up a mapping"));
        var templates=TemplateMenu();
        DockPanel.SetDock(templates,Dock.Right);
        editorHeader.Children.Insert(0,templates);
        editor.Children.Add(editorHeader);
        var keys=new Grid();keys.ColumnDefinitions.Add(new ColumnDefinition());keys.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(34)});keys.ColumnDefinitions.Add(new ColumnDefinition());
        var sourcePanel=Panel();sourcePanel.Children.Add(Text(T("按下","When pressed"),12,true));sourceKey=KeyChooser(0x14);sourceKey.MinWidth=0;sourceKey.HorizontalAlignment=HorizontalAlignment.Stretch;sourcePanel.Children.Add(sourceKey);sourcePanel.Children.Add(ModifierOptions(sourceModifiers));
        AutomationProperties.SetAutomationId(sourceKey,"remapping-source");keys.Children.Add(sourcePanel);
        var arrow=Text("→",21,true);arrow.HorizontalAlignment=HorizontalAlignment.Center;arrow.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(arrow,1);keys.Children.Add(arrow);
        var targetPanel=Panel();targetPanel.Children.Add(Text(T("改为","Send instead"),12,true));targetKey=KeyChooser(0x1B);targetKey.MinWidth=0;targetKey.HorizontalAlignment=HorizontalAlignment.Stretch;targetPanel.Children.Add(targetKey);targetPanel.Children.Add(ModifierOptions(targetModifiers));
        AutomationProperties.SetAutomationId(targetKey,"remapping-target");Grid.SetColumn(targetPanel,2);keys.Children.Add(targetPanel);editor.Children.Add(keys);
        var buttons=new WrapPanel{Margin=new Thickness(0,12,0,0)};
        saveRule=MakeButton(T("添加映射","Add mapping"),async(_,_)=>{
            if(CurrentDraft() is not { } rule || rule==editingRule)return;
            if(rule.Source==rule.Target&&rule.Modifiers==rule.TargetModifiers){MappingFeedback(T("请选择不同的目标按键。","Choose a different target key."));return;}
            var existing=settings.Rules.FirstOrDefault(r=>r.Source==rule.Source&&r.Modifiers==rule.Modifiers);
            if(existing is not null&&existing!=editingRule) {
                if(existing==rule){MappingFeedback(T("这条映射已经存在。","This mapping already exists."));return;}
                if(MessageBox.Show(this,T("这个组合已有映射，要替换吗？","This shortcut already has a mapping. Replace it?"),T("替换映射","Replace mapping"),MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            }
            if(editingRule is not null)settings.Rules.Remove(editingRule);
            settings.Rules.RemoveAll(r=>r.Source==rule.Source&&r.Modifiers==rule.Modifiers);settings.Rules.Add(rule);EndRuleEditing();await RulesChanged();
            MappingFeedback(settings.MappingEnabled&&hookReady?T("映射已保存并生效。","Mapping saved and active."):T("映射已保存。","Mapping saved."));
        });
        AutomationProperties.SetAutomationId(saveRule,"remapping-save");buttons.Children.Add(saveRule);
        cancelRule=MakeButton(T("取消","Cancel"),(_,_)=>{EndRuleEditing(restore:true);MappingFeedback("");});AutomationProperties.SetAutomationId(cancelRule,"remapping-cancel");cancelRule.Visibility=editingRule is null?Visibility.Collapsed:Visibility.Visible;buttons.Children.Add(cancelRule);
        sourceKey.SelectionChanged+=(_,_)=>UpdateDraftButtons();
        targetKey.SelectionChanged+=(_,_)=>UpdateDraftButtons();
        foreach(var control in sourceModifiers.Values.Concat(targetModifiers.Values)) {
            control.Checked+=(_,_)=>UpdateDraftButtons();
            control.Unchecked+=(_,_)=>UpdateDraftButtons();
        }
        UpdateDraftButtons();
        editor.Children.Add(buttons);mappingFeedback=Text("",12,true);mappingFeedback.Margin=new Thickness(0,10,0,0);mappingFeedback.Visibility=Visibility.Collapsed;
        AutomationProperties.SetAutomationId(mappingFeedback,"remapping-feedback");editor.Children.Add(mappingFeedback);panel.Children.Add(Card(editor));
        var saved=Panel();var savedHeader=SectionTitle(T("已保存的映射","Saved mappings"));
        removeRule=MakeButton(T("删除","Delete"),async(_,_)=>{
            if(ruleGrid.SelectedItem is not RuleRow row)return;
            if(MessageBox.Show(this,T($"删除映射「{row.Source} → {row.Target}」？",$"Delete the mapping {row.Source} → {row.Target}?"),T("删除映射","Delete mapping"),MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            settings.Rules.Remove(row.Rule);if(editingRule==row.Rule)EndRuleEditing();await RulesChanged();MappingFeedback(T("映射已删除。","Mapping deleted."));
        });AutomationProperties.SetAutomationId(removeRule,"remapping-delete");removeRule.IsEnabled=false;removeRule.Padding=new Thickness(9,4,9,4);removeRule.Margin=new Thickness(8,0,0,0);DockPanel.SetDock(removeRule,Dock.Right);savedHeader.Children.Insert(0,removeRule);
        editRule=MakeButton(T("编辑","Edit"),(_,_)=>EditSelectedRule());AutomationProperties.SetAutomationId(editRule,"remapping-edit");editRule.IsEnabled=false;editRule.Padding=new Thickness(9,4,9,4);editRule.Margin=new Thickness(8,0,0,0);DockPanel.SetDock(editRule,Dock.Right);savedHeader.Children.Insert(1,editRule);saved.Children.Add(savedHeader);
        ruleGrid=new DataGrid{IsReadOnly=true,AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,EnableColumnVirtualization=false,EnableRowVirtualization=false,MinColumnWidth=180,SelectionMode=DataGridSelectionMode.Single,SelectionUnit=DataGridSelectionUnit.FullRow,HeadersVisibility=DataGridHeadersVisibility.Column,GridLinesVisibility=DataGridGridLinesVisibility.None,RowHeight=42,MinHeight=120,MaxHeight=300,Background=Brush("CardBrush"),Foreground=Brush("TextBrush"),RowBackground=Brush("CardBrush"),AlternatingRowBackground=Brush("RaisedBrush"),BorderThickness=new Thickness(0)};
        AutomationProperties.SetAutomationId(ruleGrid,"remapping-rules");
        ruleGrid.Columns.Add(new DataGridTextColumn{Header=T("按下","When pressed"),Binding=new Binding(nameof(RuleRow.Source)),Width=new DataGridLength(1,DataGridLengthUnitType.Star)});
        ruleGrid.Columns.Add(new DataGridTextColumn{Header=T("改为","Send instead"),Binding=new Binding(nameof(RuleRow.Target)),Width=new DataGridLength(1,DataGridLengthUnitType.Star)});
        ruleGrid.SelectionChanged+=(_,_)=>{if(removeRule is not null)removeRule.IsEnabled=ruleGrid.SelectedItem is RuleRow;if(editRule is not null)editRule.IsEnabled=ruleGrid.SelectedItem is RuleRow;};
        ruleGrid.MouseDoubleClick+=(_,_)=>EditSelectedRule();saved.Children.Add(ruleGrid);
        panel.Children.Add(Card(saved));
        UpdateRules();UpdateMappingState();return panel;
    }
    private Button TemplateMenu() {
        var button=MakeButton(T("常用组合 ▾","Shortcuts ▾"),(sender,_)=>{
            var owner=(Button)sender;
            owner.ContextMenu!.PlacementTarget=owner;
            owner.ContextMenu.IsOpen=true;
        });
        AutomationProperties.SetAutomationId(button,"remapping-templates");
        var menu=new ContextMenu {
            Placement=PlacementMode.Bottom, Background=Brush("CardBrush"),
            Foreground=Brush("TextBrush"), BorderBrush=Brush("LineBrush")
        };
        var space=new InputRule(0x20,KeyModifiers.Control | KeyModifiers.Alt,0xB3);
        foreach(var template in InputRouter.MediaShortcuts.Prepend(space)) {
            var source=KeyboardKeys.Chord(template.Source,template.Modifiers,Chinese);
            var target=KeyboardKeys.Chord(template.Target,template.TargetModifiers,Chinese);
            var item=new MenuItem {Header=$"{source} → {target}", Foreground=menu.Foreground};
            AutomationProperties.SetAutomationId(item,$"remapping-template-{template.Source}");
            item.Click+=(_,_)=>{
                var existing=settings.Rules.FirstOrDefault(rule=>rule.Source==template.Source && rule.Modifiers==template.Modifiers);
                BeginRuleEditing(template,existing);
            };
            menu.Items.Add(item);
        }
        button.ContextMenu=menu;
        return button;
    }
    private InputRule? CurrentDraft() => sourceKey.SelectedItem is KeyOption source && targetKey.SelectedItem is KeyOption target
        ? new InputRule(source.Key,Modifiers(sourceModifiers),target.Key,Modifiers(targetModifiers)) : null;
    private void ShowDraft(InputRule rule) {
        loadingRuleDraft=true;
        try {
            sourceKey.SelectedValue=rule.Source;
            targetKey.SelectedValue=rule.Target;
            foreach(var (modifier,check) in sourceModifiers)check.IsChecked=rule.Modifiers.HasFlag(modifier);
            foreach(var (modifier,check) in targetModifiers)check.IsChecked=rule.TargetModifiers.HasFlag(modifier);
        } finally {loadingRuleDraft=false;}
        UpdateDraftButtons();
    }
    private void BeginRuleEditing(InputRule draft,InputRule? existing) {
        previousDraft??=CurrentDraft();
        editingRule=existing;
        ShowDraft(draft);
        MappingFeedback(existing is null
            ? T("确认按键和动作后，点「添加映射」。","Review the shortcut and choose Add mapping.")
            : T("正在编辑已保存的映射。","Editing a saved mapping."));
        sourceKey.BringIntoView();
        sourceKey.Focus();
    }
    private void EditSelectedRule() {
        if(ruleGrid.SelectedItem is RuleRow row)BeginRuleEditing(row.Rule,row.Rule);
    }
    private void EndRuleEditing(bool restore=false) {
        var next=restore?previousDraft:null;
        previousDraft=null;
        editingRule=null;
        ShowDraft(next??new InputRule(0x14,KeyModifiers.None,0x1B));
    }
    private void UpdateDraftButtons() {
        if(loadingRuleDraft||saveRule is null||cancelRule is null)return;
        var draft=CurrentDraft();
        saveRule.Content=editingRule is null?T("添加映射","Add mapping"):T("保存修改","Save changes");
        saveRule.IsEnabled=draft is not null && draft!=editingRule &&
            (draft.Source!=draft.Target || draft.Modifiers!=draft.TargetModifiers) && !settings.Rules.Contains(draft);
        cancelRule.Visibility=previousDraft is null?Visibility.Collapsed:Visibility.Visible;
    }
    private void MappingFeedback(string message){if(mappingFeedback is null)return;mappingFeedback.Text=message;mappingFeedback.Visibility=string.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;}
    private void UpdateMappingState(){if(mappingState is not null)mappingState.Text=!settings.MappingEnabled?T("已关闭 · 可以先编辑并保存规则","Off · You can still edit and save rules")
        :sessionLocked?T("锁屏时暂停","Paused while locked")
        :!hookReady?T("正在连接键盘…","Connecting to the keyboard…")
        :T($"已启用 · {settings.Rules.Count} 条映射",$"Active · {settings.Rules.Count} mappings");}
    private ComboBox KeyChooser(int selected) {
        var options = KeyboardKeys.KeyGroups.SelectMany(group =>
            group.Keys.Select(key => new KeyOption(key, KeyboardKeys.Name(key, Chinese), CategoryName(group.Category)))).ToArray();
        var view = new ListCollectionView(options);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(KeyOption.Category)));
        var header = new FrameworkElementFactory(typeof(TextBlock));
        header.SetBinding(TextBlock.TextProperty, new Binding(nameof(CollectionViewGroup.Name)));
        header.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        header.SetValue(TextBlock.MarginProperty, new Thickness(6, 5, 6, 2));
        var box = new ComboBox {
            ItemsSource = view, DisplayMemberPath = nameof(KeyOption.Name), SelectedValuePath = nameof(KeyOption.Key),
            SelectedValue = selected, MaxDropDownHeight = 320, MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left
        };
        box.GroupStyle.Add(new GroupStyle { HeaderTemplate = new DataTemplate { VisualTree = header } });
        return box;
    }
    private string CategoryName(KeyCategory category) => category switch {
        KeyCategory.Media => T("媒体与音量", "Media and volume"),
        KeyCategory.Function => T("功能键", "Function keys"),
        KeyCategory.Editing => T("编辑与导航", "Editing and navigation"),
        KeyCategory.Numpad => T("数字小键盘", "Numpad"),
        KeyCategory.Modifiers => T("修饰键", "Modifiers"),
        KeyCategory.Typing => T("字母、数字与标点", "Letters, digits and punctuation"),
        KeyCategory.Browser => T("浏览器", "Browser"),
        _ => T("系统与应用", "System and apps")
    };
    private WrapPanel ModifierOptions(Dictionary<KeyModifiers,CheckBox> destination){var row=new WrapPanel();foreach(var (modifier,name) in new[]{(KeyModifiers.Control,"Ctrl"),(KeyModifiers.Alt,"Alt"),(KeyModifiers.Shift,"Shift"),(KeyModifiers.Windows,"Win")}){var c=new CheckBox{Content=name};AutomationProperties.SetAutomationId(c,(ReferenceEquals(destination,sourceModifiers)?"source-":"target-")+name.ToLowerInvariant());destination[modifier]=c;row.Children.Add(c);}return row;}
    private static KeyModifiers Modifiers(Dictionary<KeyModifiers,CheckBox> source)=>source.Where(p=>p.Value.IsChecked==true).Aggregate(KeyModifiers.None,(value,p)=>value|p.Key);
    private void UpdateRules()=>ruleGrid.ItemsSource=settings.Rules.Select(r=>new RuleRow(r,KeyboardKeys.Chord(r.Source,r.Modifiers,Chinese),KeyboardKeys.Chord(r.Target,r.TargetModifiers,Chinese))).ToArray();
    private async Task RulesChanged(){UpdateRules();UpdateDraftButtons();await ConfigureHook();UpdateMappingState();SaveSoon();}
}
