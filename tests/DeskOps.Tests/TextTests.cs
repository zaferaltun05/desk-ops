using System.Text.Json;
using System.Text.RegularExpressions;
using DeskOps.Core;

namespace DeskOps.Tests;

public sealed class TextTests
{
    private static readonly string Root = Find();
    private static string Find()
    {
        var d = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(d, "DeskOps.slnx"))) d = Path.GetDirectoryName(d)!;
        return d;
    }
    private static Dictionary<string, string> Texts(string language) => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Root, "src/DeskOps.App/wwwroot/i18n", language + ".json")))!;
    private static string Sources(string folder, string pattern) => string.Concat(Directory.EnumerateFiles(Path.Combine(Root, folder), pattern).Select(File.ReadAllText));

    [Fact]
    public void Both_languages_have_the_same_texts_and_placeholders()
    {
        var (en, tr) = (Texts("en"), Texts("tr"));
        Assert.Equal(en.Keys.Order(), tr.Keys.Order());
        static string Holes(string s) => string.Join(",", Regex.Matches(s, @"\{\w+\}").Select(m => m.Value).Order());
        Assert.All(en.Keys, k => Assert.Equal((k, Holes(en[k])), (k, Holes(tr[k]))));
        Assert.All(en.Values.Concat(tr.Values), v => Assert.False(string.IsNullOrWhiteSpace(v)));
    }

    [Fact]
    public void Every_text_that_is_used_exists_and_every_text_is_used()
    {
        var en = Texts("en");
        var js = Sources("src/DeskOps.App/wwwroot/js", "*.js");
        var used = Regex.Matches(js, @"'([a-z]+\.[a-zA-Z]+)'").Select(m => m.Groups[1].Value).Where(k => !k.EndsWith(".svg") && !k.EndsWith(".exe") && !Regex.IsMatch(k, "^(settings.set|item.save|item.delete|data.open|rule.apply|rule.allow|run.undo|runs.clear|import.read|import.confirm|autostart.set|keys.check|keys.recording|windows..+)$"))
            .Concat(Regex.Matches(Sources("src/DeskOps.Core", "*.cs"), @"""((?:error|skip|did|undo)\.[a-zA-Z]+)""").Select(m => m.Groups[1].Value))
            .Concat(new[] { "move", "copy", "rename", "recycle" }.SelectMany(a => new[] { $"did.{a}", $"will.{a}", $"do.{a}" })).ToHashSet();
        Assert.Equal([], used.Where(k => !en.ContainsKey(k)));
        // Keys that are put together in the page, by their beginning.
        var prefixes = Regex.Matches(js, @"`(\w+)\.\$\{").Select(m => m.Groups[1].Value + ".").Concat(["profile.", "rule.", "shortcut.", "schedule.", "layout."]).ToArray();
        Assert.Equal([], en.Keys.Where(k => !used.Contains(k) && !prefixes.Any(k.StartsWith)));
        Assert.All(Layouts.WindowCommands, c => Assert.True(en.ContainsKey("window." + c) && js.Contains($"'{c}'")));
    }

    [Theory]
    [InlineData("en")] [InlineData("tr")]
    public void The_examples_are_valid(string language)
    {
        var b = Transfer.Read(File.ReadAllText(Path.Combine(Root, "samples", $"examples.{language}.deskops.json")));
        Assert.Equal(8, b.Items.Count());
    }
}
