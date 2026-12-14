using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SelectionAssistant.Core;

namespace SelectionAssistant.Windows;

public sealed class WordRequestedEventArgs(RoutedEvent routedEvent, string word, string sentence, string? meaning = null) : RoutedEventArgs(routedEvent)
{
    public string Word { get; } = word;
    public string Sentence { get; } = sentence;
    public string? Meaning { get; } = meaning;
}

// Makes the English words in a TextBox look-up-able, like PiliPlus's subtitles: a click on a word in read-only
// text ("Click"), or a double-click in editable text ("DoubleClick"), raises WordRequested with its sentence.
// Hit-testing the real text layout keeps wrapping, selection and copy working as before.
public static class WordLookup
{
    public static readonly DependencyProperty ModeProperty = DependencyProperty.RegisterAttached("Mode", typeof(string), typeof(WordLookup), new PropertyMetadata(null, OnModeChanged));
    public static readonly RoutedEvent WordRequestedEvent = EventManager.RegisterRoutedEvent("WordRequested", RoutingStrategy.Bubble, typeof(EventHandler<WordRequestedEventArgs>), typeof(WordLookup));
    public static string? GetMode(DependencyObject element) => (string?)element.GetValue(ModeProperty);
    public static void SetMode(DependencyObject element, string? value) => element.SetValue(ModeProperty, value);

    private static void OnModeChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not TextBox box) return;
        if ((string?)e.NewValue == "Click")
        {
            box.PreviewMouseLeftButtonUp += Clicked;
            box.MouseMove += Hovered;
        }
        else if ((string?)e.NewValue == "DoubleClick") box.MouseDoubleClick += DoubleClicked;
    }

    private static Match? WordAt(TextBox box, Point point)
    {
        var index = box.GetCharacterIndexFromPoint(point, false);
        return index < 0 ? null : EcDictionary.Word.Matches(box.Text).FirstOrDefault(m => index >= m.Index && index < m.Index + m.Length);
    }

    private static void Hovered(object sender, MouseEventArgs e)
    {
        var box = (TextBox)sender;
        box.Cursor = e.LeftButton == MouseButtonState.Released && WordAt(box, e.GetPosition(box)) is not null ? Cursors.Hand : Cursors.IBeam;
    }

    private static void Clicked(object sender, MouseButtonEventArgs e)
    {
        var box = (TextBox)sender;
        if (box.SelectionLength > 0 || WordAt(box, e.GetPosition(box)) is not { } match) return;
        box.RaiseEvent(new WordRequestedEventArgs(WordRequestedEvent, match.Value, Sentence(box.Text, match.Index)));
    }

    // The TextBox selects the double-clicked word itself; read it once that has happened.
    private static void DoubleClicked(object sender, MouseButtonEventArgs e)
    {
        var box = (TextBox)sender;
        box.Dispatcher.BeginInvoke(() =>
        {
            var word = box.SelectedText.Trim();
            if (Regex.IsMatch(word, @"^[A-Za-z]+(?:['’-][A-Za-z]+)*$"))
                box.RaiseEvent(new WordRequestedEventArgs(WordRequestedEvent, word, Sentence(box.Text, box.SelectionStart)));
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    public static string Sentence(string text, int index)
    {
        var ends = ".!?。！？\n".ToCharArray();
        var start = index > 0 ? text.LastIndexOfAny(ends, index - 1) + 1 : 0;
        var end = text.IndexOfAny(ends, index);
        return text[start..(end < 0 ? text.Length : end + 1)].Trim();
    }
}

// What the word card shows, from the same offline dictionary entry that gets saved to the 生词本.
public sealed class WordCard : Observable
{
    private static readonly Dictionary<string, string> TagNames = new() { ["zk"] = "中考", ["gk"] = "高考", ["cet4"] = "四级", ["cet6"] = "六级", ["ky"] = "考研", ["toefl"] = "托福", ["ielts"] = "雅思", ["gre"] = "GRE" };
    private readonly VocabularyService? vocabulary;
    private readonly string title;
    public string Word { get; }
    public string Sentence { get; }
    public JsonObject? Entry { get; }
    public string Phonetic { get; }
    public string Meaning { get; }
    public string Note { get; }
    public string Forms { get; }
    public IReadOnlyList<string> Tags { get; }
    public bool Found => Entry is not null;
    public bool IsSaved => vocabulary?.Contains(Word) == true;
    public ICommand ToggleSave { get; }
    public ICommand Speak { get; }
    public ICommand Explain { get; }

    public WordCard(string word, string sentence, string? chunkMeaning, VocabularyService? vocabulary, string title, Action<string> speak, Action<string, string> explain)
    {
        this.vocabulary = vocabulary;
        this.title = title;
        Word = word.Trim();
        Sentence = sentence;
        Entry = EcDictionary.LookupForStudy(Word);
        if (Entry is null && chunkMeaning is { Length: > 0 }) Entry = new JsonObject { ["word"] = Word, ["phonetic"] = "", ["translation"] = chunkMeaning };
        var baseEntry = Entry?["baseEntry"] as JsonObject;
        string Text(JsonObject? node, string key) => node?[key]?.GetValue<string>() ?? "";
        var headword = Text(Entry, "word");
        Phonetic = Text(Entry, "phonetic") is { Length: > 0 } p ? $"/{p}/" : Text(baseEntry, "phonetic") is { Length: > 0 } bp ? $"/{bp}/" : "";
        // Like PiliPlus: an inflection shows its base word's meanings.
        Meaning = (baseEntry is not null && Text(baseEntry, "translation").Length > 0 ? Text(baseEntry, "translation") : Text(Entry, "translation")).Replace("\\n", "\n").Trim();
        if (Entry is null) Meaning = "词典里没有收录这个词。可以先收藏，或者让 AI 结合句子讲解。";
        Note = baseEntry is not null ? $"{Word} 是 {Text(baseEntry, "word")} 的变形，下面是原形的释义"
            : headword.Length > 0 && !headword.Equals(Word, StringComparison.OrdinalIgnoreCase) ? $"原形：{headword}" : "";
        Forms = EcDictionary.Forms(Text(baseEntry ?? Entry, "exchange"));
        Tags = Text(baseEntry ?? Entry, "tag").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => TagNames.GetValueOrDefault(t)).OfType<string>().ToList();
        ToggleSave = new RelayCommand(() =>
        {
            if (vocabulary is null) return;
            if (IsSaved) vocabulary.Remove(Word); else vocabulary.Save(Word, Entry, Sentence, this.title);
            Notify(nameof(IsSaved));
        }, () => vocabulary is not null);
        Speak = new RelayCommand(() => speak(Word));
        Explain = new RelayCommand(() => explain(Word, Sentence));
    }
}
