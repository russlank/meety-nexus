using System.Text;

namespace Meety.Nexus.Server.Messaging;

/// <summary>Files of text: found from their first bytes when they are uploaded, and saved with their language, so that
/// clients can show them as code without downloading them first.</summary>
public static class TextFiles
{
    /// <summary>The longest language name kept with a file.</summary>
    public const int MaxLanguageLength = 32;

    /// <summary>Plain text, with no language of its own.</summary>
    public const string Plain = "text";

    /// <summary>By the ending of the name, as the code viewers name them.</summary>
    private static readonly Dictionary<string, string> s_byEnding = new(StringComparer.OrdinalIgnoreCase)
    {
        ["txt"] = Plain,
        ["text"] = Plain,
        ["log"] = Plain,
        ["csv"] = Plain,
        ["tsv"] = Plain,
        ["ini"] = Plain,
        ["cfg"] = Plain,
        ["conf"] = Plain,
        ["env"] = Plain,
        ["properties"] = Plain,
        ["md"] = "md",
        ["markdown"] = "md",
        ["json"] = "json",
        ["jsonc"] = "json",
        ["json5"] = "json",
        ["ipynb"] = "json",
        ["xml"] = "xml",
        ["xsd"] = "xml",
        ["xsl"] = "xml",
        ["svg"] = "xml",
        ["csproj"] = "xml",
        ["props"] = "xml",
        ["targets"] = "xml",
        ["slnx"] = "xml",
        ["config"] = "xml",
        ["resx"] = "xml",
        ["html"] = "html",
        ["htm"] = "html",
        ["css"] = "css",
        ["scss"] = "css",
        ["less"] = "css",
        ["js"] = "js",
        ["mjs"] = "js",
        ["cjs"] = "js",
        ["jsx"] = "jsx",
        ["ts"] = "ts",
        ["mts"] = "ts",
        ["cts"] = "ts",
        ["tsx"] = "tsx",
        ["cs"] = "cs",
        ["csx"] = "cs",
        ["java"] = "java",
        ["kt"] = "kotlin",
        ["kts"] = "kotlin",
        ["swift"] = "swift",
        ["go"] = "go",
        ["rs"] = "rust",
        ["py"] = "python",
        ["rb"] = "ruby",
        ["php"] = "php",
        ["c"] = "c",
        ["h"] = "c",
        ["cpp"] = "cpp",
        ["cc"] = "cpp",
        ["cxx"] = "cpp",
        ["hpp"] = "cpp",
        ["hh"] = "cpp",
        ["sh"] = "sh",
        ["bash"] = "sh",
        ["zsh"] = "sh",
        ["ps1"] = "powershell",
        ["psm1"] = "powershell",
        ["sql"] = "sql",
        ["yaml"] = "yaml",
        ["yml"] = "yaml",
        ["toml"] = "toml",
        ["diff"] = "diff",
        ["patch"] = "diff",
        ["dockerfile"] = "dockerfile",
    };

    /// <summary>Names that have no ending of their own.</summary>
    private static readonly Dictionary<string, string> s_byName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dockerfile"] = "dockerfile",
        ["containerfile"] = "dockerfile",
        ["makefile"] = Plain,
        ["readme"] = Plain,
        ["license"] = Plain,
        ["copying"] = Plain,
        [".gitignore"] = Plain,
        [".editorconfig"] = Plain,
    };

    /// <summary>The language of a file of text, or <see cref="Plain"/>; <c>null</c> if the file is not text: not UTF-8
    /// (a byte order mark is allowed), or with a NUL byte or other control characters than tabs, line ends and form
    /// feeds. Only the first bytes are read: a character cut at their end counts when the file goes on.</summary>
    /// <param name="head">The first bytes.</param>
    /// <param name="complete">Whether <paramref name="head"/> is the whole file.</param>
    /// <param name="name">The cleaned name.</param>
    public static string? LanguageOf(ReadOnlySpan<byte> head, bool complete, string name)
    {
        if (head.IsEmpty || !IsText(head, complete))
        {
            return null;
        }

        return ByName(name) ?? ByContent(head) ?? Plain;
    }

    /// <summary>Whether a file of this type is looked at for text: text types, JSON, XML and scripts, and files of no
    /// useful type. A file declared as a video, a picture or a document stays what it was declared.</summary>
    public static bool MayBeText(string contentType) =>
        contentType.StartsWith("text/", StringComparison.Ordinal)
        || contentType.EndsWith("+json", StringComparison.Ordinal) || contentType.EndsWith("+xml", StringComparison.Ordinal)
        || contentType is "application/octet-stream" or "application/json" or "application/xml" or "application/javascript"
            or "application/x-sh" or "application/x-yaml" or "application/yaml" or "application/toml" or "application/sql";

    /// <summary>What a declared type says for a text file: kept when it is a text type, else <c>text/plain</c>.</summary>
    public static string ContentTypeOf(string found) =>
        found.StartsWith("text/", StringComparison.Ordinal) || found is "application/json" or "application/xml"
            ? found
            : "text/plain";

    private static bool IsText(ReadOnlySpan<byte> head, bool complete)
    {
        ReadOnlySpan<byte> bytes = head.StartsWith("\xEF\xBB\xBF"u8) ? head[3..] : head;
        foreach (byte b in bytes)
        {
            if (b < 0x20 && b is not ((byte)'\t' or (byte)'\n' or (byte)'\r' or 0x0C))
            {
                return false;
            }
        }

        int at = 0;
        while (at < bytes.Length)
        {
            System.Buffers.OperationStatus status = Rune.DecodeFromUtf8(bytes[at..], out Rune rune, out int used);
            if (status == System.Buffers.OperationStatus.NeedMoreData && !complete)
            {
                return true;
            }

            if (status != System.Buffers.OperationStatus.Done || rune.Value == 0x7F)
            {
                return false;
            }

            at += used;
        }

        return true;
    }

    private static string? ByName(string name)
    {
        if (s_byName.TryGetValue(name, out string? named))
        {
            return named;
        }

        int dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1 && s_byEnding.TryGetValue(name[(dot + 1)..], out string? language)
            ? language
            : null;
    }

    private static string? ByContent(ReadOnlySpan<byte> head)
    {
        ReadOnlySpan<byte> start = head.StartsWith("\xEF\xBB\xBF"u8) ? head[3..] : head;
        start = start.TrimStart(" \t\r\n"u8);
        if (start.StartsWith("<?xml"u8))
        {
            return "xml";
        }

        if (StartsWithIgnoringCase(start, "<!doctype html"u8) || StartsWithIgnoringCase(start, "<html"u8))
        {
            return "html";
        }

        if (start.StartsWith("#!"u8))
        {
            return "sh";
        }

        return start.Length > 0 && start[0] is (byte)'{' or (byte)'[' ? "json" : null;
    }

    private static bool StartsWithIgnoringCase(ReadOnlySpan<byte> text, ReadOnlySpan<byte> lower)
    {
        if (text.Length < lower.Length)
        {
            return false;
        }

        for (int i = 0; i < lower.Length; i++)
        {
            byte b = text[i];
            if ((b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b | 0x20) : b) != lower[i])
            {
                return false;
            }
        }

        return true;
    }
}
