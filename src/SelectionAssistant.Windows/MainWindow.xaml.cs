using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using SelectionAssistant.Core;

namespace SelectionAssistant.Windows;

public sealed record VocabularyRow(string Word, string Phonetic, string Meaning, string Sentence, string Origin);

public partial class MainWindow : Window
{
    private readonly App owner;
    public MainWindow(App owner)
    {
        this.owner = owner;
        InitializeComponent();
        VersionLabel.Text = AppVersion.Label;
        TranslationView.DataContext = owner.Session;
        SyncStatus.DataContext = owner.Vocabulary;
        SelectionToggle.IsChecked = owner.Settings.SelectionEnabled;
        UpdateStartupToggle();
        SourceInitialized += (_, _) => Native.Theme(this);
        owner.Vocabulary.Changed += RefreshVocabulary;
        RefreshLibrary();
        RefreshVocabulary();
    }
    private void ShowPage(UIElement page, string title)
    {
        foreach (var panel in new UIElement[] { TranslationView, LibraryPanel, VocabularyPanel }) panel.Visibility = panel == page ? Visibility.Visible : Visibility.Collapsed;
        DemoButton.Visibility = page == TranslationView ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = title;
    }
    internal void ShowTranslation()
    {
        ShowPage(TranslationView, "翻译");
        PageSubtitle.Text = "中文译成地道英文，英文译成通顺中文；点英文单词可以查词、收藏。";
        TranslateNav.IsChecked = true;
    }
    // Checked (not Click) so keyboard and UI Automation selection switch pages too.
    private void TranslateNav_Checked(object sender, RoutedEventArgs e) { if (VocabularyPanel is not null) ShowTranslation(); }
    private void CardsNav_Checked(object sender, RoutedEventArgs e)
    {
        ShowPage(LibraryPanel, "记录");
        CardsNav.IsChecked = true;
        RefreshLibrary();
    }
    private void VocabularyNav_Checked(object sender, RoutedEventArgs e)
    {
        ShowPage(VocabularyPanel, "生词本");
        RefreshVocabulary();
        if (owner.Vocabulary.Configured) _ = owner.Vocabulary.SyncAsync();
    }
    internal void RefreshLibrary()
    {
        if (CardsList is null) return;
        var query = SearchBox.Text.Trim();
        var cards = owner.Cards.Where(c => query.Length == 0 || (c.Original + c.Translation + c.Source + string.Concat((c.Expressions ?? new()).Select(x => x.Phrase + x.Meaning))).Contains(query, StringComparison.OrdinalIgnoreCase)).OrderByDescending(c => c.CreatedAt).ToList();
        CardsList.ItemsSource = cards;
        SearchHint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyLibrary.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = owner.LibraryError ?? (query.Length == 0 ? "还没有记录。\n划词翻译一句话，原文、译文、语块和追问会自动存到这里。" : "没有找到匹配的记录，换个关键词试试。");
        CardCount.Text = owner.Cards.Count == 0 ? "" : owner.Cards.Count.ToString();
        if (LibraryPanel.Visibility == Visibility.Visible) PageSubtitle.Text = owner.Cards.Count == 0 ? "每次翻译和追问都会自动存在这里。" : $"共 {owner.Cards.Count} 条 · 每次翻译和追问自动保存，点开可以接着问。";
    }
    // Words from every app that shares the 生词本 (PiliPlus, PiliTube, 拾句), newest first.
    private void RefreshVocabulary()
    {
        if (WordsList is null) return;
        var query = WordSearch.Text.Trim();
        var rows = owner.Vocabulary.Words.Select(Row).Where(r => query.Length == 0 || (r.Word + r.Meaning + r.Sentence).Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        WordsList.ItemsSource = rows;
        WordSearchHint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyWords.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyWordsText.Text = query.Length == 0 ? "还没有生词。\n在译文、原文或 AI 回答里点英文单词，就能查词并收藏到这里。" : "没有找到匹配的单词。";
        WordCount.Text = owner.Vocabulary.Count == 0 ? "" : owner.Vocabulary.Count.ToString();
        if (VocabularyPanel.Visibility == Visibility.Visible)
            PageSubtitle.Text = owner.Vocabulary.Configured ? $"共 {owner.Vocabulary.Count} 个 · 和 PiliPlus、PiliTube 共用同一个生词本" : $"共 {owner.Vocabulary.Count} 个 · 在“模型与偏好”里开启云同步，就能和 PiliPlus 共用";
    }
    private static VocabularyRow Row(JsonObject word)
    {
        string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";
        var entry = word["entry"] as JsonObject;
        var meaning = Text((entry?["baseEntry"] as JsonObject)?["translation"]) is { Length: > 0 } baseMeaning ? baseMeaning : Text(entry?["translation"]);
        var phonetic = Text(entry?["phonetic"]);
        var context = (word["contexts"] as JsonArray)?.OfType<JsonObject>().LastOrDefault();
        var video = Text(context?["video"] ?? word["video"]);
        var origin = Text(context?["title"]) is { Length: > 0 } title ? title
            : video.StartsWith("web:https://www.youtube.com", StringComparison.Ordinal) ? "YouTube · PiliTube"
            : video.StartsWith("BV", StringComparison.Ordinal) || video.Contains(':') ? "B 站 · PiliPlus" : "拾句";
        var time = word["updatedAt"] is JsonValue stamp && stamp.TryGetValue<long>(out var ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("M月d日") : "";
        return new(Text(word["word"]), phonetic.Length > 0 ? $"/{phonetic}/" : "", meaning.Replace("\n", "；"), Text(context?["sentence"] ?? word["sentence"]), time.Length > 0 ? $"{origin} · {time}" : origin);
    }
    private void WordSearch_Changed(object sender, TextChangedEventArgs e) { if (IsInitialized) RefreshVocabulary(); }
    private void SyncWords_Click(object sender, RoutedEventArgs e) => _ = owner.Vocabulary.SyncAsync();
    private void SpeakWord_Click(object sender, RoutedEventArgs e) => owner.Session.SpeakText(((VocabularyRow)((Button)sender).DataContext).Word);
    private void RemoveWord_Click(object sender, RoutedEventArgs e) => owner.Vocabulary.Remove(((VocabularyRow)((Button)sender).DataContext).Word);
    private void Search_Changed(object sender, TextChangedEventArgs e) { if (IsInitialized) RefreshLibrary(); }
    private void Settings_Click(object sender, RoutedEventArgs e) => owner.ShowSettings();
    private void Demo_Click(object sender, RoutedEventArgs e) { ShowTranslation(); owner.Session.LoadDemo(); }
    private void SelectionToggle_Click(object sender, RoutedEventArgs e) => owner.ToggleSelection(SelectionToggle.IsChecked == true);
    internal void UpdateSelectionToggle() => SelectionToggle.IsChecked = owner.Settings.SelectionEnabled;
    internal void UpdateStartupToggle() { try { StartupToggle.IsChecked = StartupRegistration.IsEnabled(); } catch (Exception) { StartupToggle.IsEnabled = false; } }
    private void StartupToggle_Click(object sender, RoutedEventArgs e) => owner.ToggleStartup(StartupToggle.IsChecked == true);
    private void OpenCard_Click(object sender, RoutedEventArgs e) { owner.Session.OpenCard((LearningCard)((Button)sender).DataContext); ShowTranslation(); }
    private void DeleteCard_Click(object sender, RoutedEventArgs e)
    {
        var card = (LearningCard)((Button)sender).DataContext;
        owner.DeleteCard(card.Id);
        RefreshLibrary();
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!owner.Exiting) { e.Cancel = true; Hide(); owner.Session.Status = "应用已留在系统托盘，全局划词继续运行。"; }
        base.OnClosing(e);
    }
}
