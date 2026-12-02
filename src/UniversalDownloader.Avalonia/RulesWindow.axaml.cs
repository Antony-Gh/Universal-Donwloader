using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using UniversalDownloader.Core;

namespace UniversalDownloader.Avalonia;

public partial class RulesWindow : Window
{
    private readonly ObservableCollection<RoutingRuleModel> _rules = new();
    private readonly bool _isArabic;

    public RulesWindow() : this(false)
    {
    }

    public RulesWindow(bool isArabic = false)
    {
        InitializeComponent();
        _isArabic = isArabic;

        if (_isArabic)
        {
            FlowDirection = FlowDirection.RightToLeft;
            Title = "منشئ القواعد الذكية التلقائية";
            HeaderTitleText.Text = "منشئ القواعد الذكية (Smart Auto-Rules)";
            HeaderSubtitleText.Text = "توجيه التحميلات تلقائياً لصيغ أو جودات أو مجلدات محددة حسب المنصة أو الكلمات المفتاحية أو المدة.";
            ResetDefaultsButton.Content = "استعادة الافتراضي";
            AddRuleHeaderText.Text = "+ إضافة قاعدة توجيه جديدة";
            RuleNameLabel.Text = "اسم القاعدة";
            PlatformsLabel.Text = "المنصات (مفصولة بفاصلة)";
            KeywordsLabel.Text = "كلمات العنوان (مفصولة بفاصلة)";
            TargetFormatLabel.Text = "الصيغة";
            TargetQualityLabel.Text = "الجودة";
            AudioFormatLabel.Text = "صيغة الصوت";
            SubfolderLabel.Text = "المجلد الفرعي";
            MinDurLabel.Text = "أقل مدة (ث):";
            MaxDurLabel.Text = "أقصى مدة (ث):";
            RuleTranscribeCheck.Content = "ترجمة Whisper";
            RuleSplitChaptersCheck.Content = "تقسيم الفصول";
            AddRuleButton.Content = "+ إضافة القاعدة";
            CancelButton.Content = "إغلاق";
            SaveButton.Content = "حفظ القواعد";
        }

        LoadRulesIntoUi(RulesStore.LoadRules());
    }

    private void LoadRulesIntoUi(List<RoutingRuleModel> list)
    {
        _rules.Clear();
        foreach (var r in list) _rules.Add(r);
        RulesListBox.ItemsSource = _rules;
    }

    private static List<string> ParseCsv(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new List<string>();
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? GetSelectedComboText(ComboBox combo)
    {
        var val = (combo.SelectedItem as ComboBoxItem)?.Content?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(val) || val.Equals("Auto", StringComparison.OrdinalIgnoreCase) ? null : val;
    }

    private void AddRuleButton_Click(object? sender, RoutedEventArgs e)
    {
        var name = RuleNameBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            StatusText.Text = _isArabic ? "يرجى إدخال اسم للقاعدة." : "Please enter a rule name.";
            return;
        }

        double? minDur = double.TryParse(MinDurationBox.Text?.Trim(), out var mn) && mn > 0 ? mn : null;
        double? maxDur = double.TryParse(MaxDurationBox.Text?.Trim(), out var mx) && mx > 0 ? mx : null;

        var actions = new RoutingRuleActions
        {
            Format = GetSelectedComboText(TargetFormatCombo),
            Quality = GetSelectedComboText(TargetQualityCombo),
            AudioFormat = GetSelectedComboText(AudioFormatCombo),
            OutputSubfolder = string.IsNullOrWhiteSpace(SubfolderBox.Text) ? null : SubfolderBox.Text.Trim(),
            Transcribe = RuleTranscribeCheck.IsChecked == true ? true : null,
            SplitChapters = RuleSplitChaptersCheck.IsChecked == true ? true : null,
        };

        var rule = new RoutingRuleModel
        {
            Name = name,
            Enabled = true,
            Platforms = ParseCsv(PlatformsBox.Text),
            Keywords = ParseCsv(KeywordsBox.Text),
            MinDuration = minDur,
            MaxDuration = maxDur,
            Actions = actions,
        };

        _rules.Add(rule);

        // Clear inputs for next rule
        RuleNameBox.Text = string.Empty;
        PlatformsBox.Text = string.Empty;
        KeywordsBox.Text = string.Empty;
        SubfolderBox.Text = string.Empty;
        MinDurationBox.Text = string.Empty;
        MaxDurationBox.Text = string.Empty;
        TargetFormatCombo.SelectedIndex = 0;
        TargetQualityCombo.SelectedIndex = 0;
        AudioFormatCombo.SelectedIndex = 0;
        RuleTranscribeCheck.IsChecked = false;
        RuleSplitChaptersCheck.IsChecked = false;

        StatusText.Text = _isArabic ? $"تمت إضافة القاعدة: {rule.Name}" : $"Added rule: {rule.Name} (click Save Rules to apply)";
    }

    private void DeleteRuleButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is RoutingRuleModel rule)
        {
            _rules.Remove(rule);
            StatusText.Text = _isArabic ? $"تم حذف القاعدة: {rule.Name}" : $"Removed rule: {rule.Name}";
        }
    }

    private void ResetDefaultsButton_Click(object? sender, RoutedEventArgs e)
    {
        LoadRulesIntoUi(RulesStore.GetDefaultRules());
        StatusText.Text = _isArabic ? "تمت استعادة القواعد الافتراضية." : "Restored default smart rules (click Save Rules to persist).";
    }

    private void SaveButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            RulesStore.SaveRules(_rules);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void CancelButton_Click(object? sender, RoutedEventArgs e) => Close();
}
