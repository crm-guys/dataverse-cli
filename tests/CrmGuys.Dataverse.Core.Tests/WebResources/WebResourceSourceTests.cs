using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebResources;

namespace CrmGuys.Dataverse.Core.Tests.WebResources;

public sealed class WebResourceSourceTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Config_lists_a_script_with_its_language_files()
    {
        Files("dist/account.js", "strings/account.1031.resx", "strings/english.resx");
        Config("""
            {
              // a comment
              "solution": "contoso_core",
              "typescript": { "output": "typings" },
              "webresources": {
                "files": [
                  {
                    "uniquename": "cts_/scripts/account.js",
                    "displayname": "Account form",
                    "file": "dist\\account.js",
                    "languagefiles": [
                      { "uniquename": "cts_/strings/account.1031.resx", "file": "strings/account.1031.resx" },
                      { "uniquename": "cts_/strings/account.en.resx", "displayname": "English", "file": "strings/english.resx", "language": 1033 },
                    ]
                  },
                ]
              }
            }
            """);

        var source = WebResourceSource.Read(null, null, _temp.Path);

        Assert.Equal("contoso_core", source.Solution);
        var files = source.Files.ToDictionary(f => f.Name);
        Assert.Equal(3, files.Count);
        var script = files["cts_/scripts/account.js"];
        Assert.Equal((3, "Account form", null), (script.Type, script.DisplayName, script.Language));
        Assert.Equal(_temp.Combine("dist", "account.js"), script.Path);
        Assert.Equal(["cts_/strings/account.1031.resx", "cts_/strings/account.en.resx"], script.LanguageFiles);
        Assert.Equal((12, null, 1031), Values(files["cts_/strings/account.1031.resx"]));
        Assert.Equal((12, "English", 1033), Values(files["cts_/strings/account.en.resx"]));

        static (int, string?, int?) Values(WebResourceFile file) => (file.Type, file.DisplayName, file.Language);
    }

    [Fact]
    public void Language_in_the_config_wins_over_the_number_in_the_name()
    {
        Files("a.js", "a.1033.resx");
        Config(Entries("""{ "uniquename": "cts_/a.js", "file": "a.js", "languagefiles": [{ "uniquename": "cts_/a.1033.resx", "file": "a.1033.resx", "language": 2057 }] }"""));

        Assert.Equal(2057, WebResourceSource.Read(null, null, _temp.Path).Files.Single(f => f.Type == 12).Language);
    }

    [Fact]
    public void Scripts_can_share_a_language_file()
    {
        Files("a.js", "b.js", "a.1033.resx");
        const string shared = """[{ "uniquename": "cts_/a.1033.resx", "file": "a.1033.resx" }]""";
        Config(Entries(
            $$"""{ "uniquename": "cts_/a.js", "file": "a.js", "languagefiles": {{shared}} }""",
            $$"""{ "uniquename": "cts_/b.js", "file": "b.js", "languagefiles": {{shared}} }"""));

        var files = WebResourceSource.Read(null, null, _temp.Path).Files;

        Assert.Equal(3, files.Count);
        Assert.All(files.Where(f => f.Type == 3), f => Assert.Equal(["cts_/a.1033.resx"], f.LanguageFiles));
    }

    [Fact]
    public void Every_wrong_entry_is_reported_at_once()
    {
        Files("a.js", "a.css", "a.ts", "strings.resx");
        Config(Entries(
            """{ "uniquename": "cts_/a.js", "file": "a.js", "languagefiles": [{ "uniquename": "cts_/strings.resx", "file": "strings.resx" }, { "uniquename": "cts_/x.js", "file": "a.js" }] }""",
            """{ "uniquename": "CTS_/A.js", "file": "a.js" }""",
            """{ "uniquename": "cts_/missing.js", "file": "missing.js" }""",
            """{ "uniquename": "cts_/a.ts", "file": "a.ts" }""",
            """{ "file": "a.js" }""",
            """{ "uniquename": "cts_/b.js", "filename": "a.js", "file": "a.js" }""",
            """{ "uniquename": "cts_/a.css", "file": "a.css", "languagefiles": [{ "uniquename": "cts_/a.1033.resx", "file": "strings.resx" }] }"""));

        var message = Assert.Throws<InputException>(() => WebResourceSource.Read(null, null, _temp.Path)).Message;

        Assert.Equal(
            [
                "webresources.files[0].languagefiles[0]: the language of 'cts_/strings.resx' is unknown; name it like 'account.1031.resx', or set language.",
                "webresources.files[0].languagefiles[1]: 'a.js' is no .resx file.",
                "webresources.files[1]: 'CTS_/A.js' is listed before.",
                "webresources.files[2]: the file 'missing.js' does not exist.",
            ],
            message.Split('\n').Skip(1).Take(4).Select(line => line.Trim()));
        Assert.Contains("files[3]: 'a.ts' is no web resource", message, StringComparison.Ordinal);
        Assert.Contains("files[4]: uniquename and file are required.", message, StringComparison.Ordinal);
        Assert.Contains("files[5]: unknown property 'filename'", message, StringComparison.Ordinal);
        Assert.Contains("files[6]: only a script has languagefiles", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "webresources": """, "Cannot read")]
    [InlineData("""{ "solution": "contoso_core" }""", "lists no files")]
    [InlineData("""{ "webresources": { "files": [] } }""", "lists no files")]
    [InlineData("""{ "webresources": { "folder": "dist", "files": [] } }""", "unknown property 'folder'")]
    public void A_config_without_usable_files_is_an_input_error(string json, string expected)
    {
        Config(json);

        Assert.Contains(expected, Assert.Throws<InputException>(() => WebResourceSource.Read(null, null, _temp.Path)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Folder_names_files_by_their_path_and_finds_language_files_next_to_scripts()
    {
        Files(
            "dist/cts_/forms/account.js", "dist/cts_/forms/account.1031.resx", "dist/cts_/forms/account.1033.resx", "dist/cts_/forms/account.js.map",
            "dist/cts_/forms/account.meta.json", "dist/cts_/strings/contact.1033.resx", "dist/.cache/cts_/x.js");

        var source = WebResourceSource.Read("dist", null, _temp.Path);

        Assert.Equal(
            ["cts_/forms/account.1031.resx", "cts_/forms/account.1033.resx", "cts_/forms/account.js", "cts_/strings/contact.1033.resx"],
            source.Files.Select(f => f.Name));
        Assert.Equal([1031, 1033, null, 1033], source.Files.Select(f => f.Language));
        Assert.Equal(["cts_/forms/account.1031.resx", "cts_/forms/account.1033.resx"], source.Files[2].LanguageFiles);
        Assert.Equal(["cts_/forms/account.js.map", "cts_/forms/account.meta.json"], source.Skipped);
        Assert.Null(source.Solution);
    }

    [Fact]
    public void Folder_puts_the_name_prefix_in_front()
    {
        Files("dist/scripts/main.js");

        Assert.Equal("cts_/scripts/main.js", Assert.Single(WebResourceSource.Read("dist", "cts_/", _temp.Path).Files).Name);
    }

    [Fact]
    public void Folder_without_a_publisher_prefix_is_an_input_error()
    {
        Files("dist/scripts/main.js");

        var error = Assert.Throws<InputException>(() => WebResourceSource.Read("dist", null, _temp.Path));

        Assert.Contains("scripts/main.js", error.Message, StringComparison.Ordinal);
        Assert.Contains("--name-prefix", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Folder_that_holds_a_config_is_deployed_by_it()
    {
        Files("project/a.js", "project/cts_/other.js");
        File.WriteAllText(_temp.Combine("project", WebResourceConfig.FileName), Entries("""{ "uniquename": "cts_/a.js", "file": "a.js" }"""));

        Assert.Equal("cts_/a.js", Assert.Single(WebResourceSource.Read("project", null, _temp.Path).Files).Name);
        Assert.Throws<InputException>(() => WebResourceSource.Read("project", "cts_/", _temp.Path));
    }

    [Theory]
    [InlineData(null, "dv webresource init")]
    [InlineData("missing", "does not exist")]
    [InlineData("empty", "holds no web resources")]
    public void Nothing_to_deploy_is_an_input_error(string? path, string expected)
    {
        _temp.CreateDirectory("empty");

        Assert.Contains(expected, Assert.Throws<InputException>(() => WebResourceSource.Read(path, null, _temp.Path)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Created_config_lists_what_the_folder_holds()
    {
        Files("dist/cts_/account.js", "dist/cts_/account.1033.resx", "dist/cts_/logo.svg");
        var folder = WebResourceSource.Read("dist", null, _temp.Path);

        var path = WebResourceConfig.Create(_temp.Path, "contoso_core", folder, overwrite: false);
        var config = WebResourceSource.Read(null, null, _temp.Path);

        Assert.Equal(_temp.Combine(WebResourceConfig.FileName), path);
        Assert.Equal("contoso_core", config.Solution);
        Assert.Equal(
            folder.Files.Select(f => (f.Name, f.Path, f.Language, string.Join(",", f.LanguageFiles))).Order(),
            config.Files.Select(f => (f.Name, f.Path, f.Language, string.Join(",", f.LanguageFiles))).Order());
        Assert.Throws<InputException>(() => WebResourceConfig.Create(_temp.Path, null, folder, overwrite: false));
        WebResourceConfig.Create(_temp.Path, null, null, overwrite: true);
        Assert.Contains("languagefiles", File.ReadAllText(path), StringComparison.Ordinal);
    }

    private static string Entries(params string[] entries) => $$"""{ "webresources": { "files": [ {{string.Join(", ", entries)}} ] } }""";

    private void Config(string json) => File.WriteAllText(_temp.Combine(WebResourceConfig.FileName), json);

    private void Files(params string[] paths)
    {
        foreach (var path in paths)
        {
            var full = _temp.Combine(path.Split('/'));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, path);
        }
    }
}
