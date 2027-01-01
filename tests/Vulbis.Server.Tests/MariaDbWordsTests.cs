using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MySqlConnector;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>Every query in the server's source has its words in MariaDB, and MariaDB, when there is one, understands them.</summary>
public sealed partial class MariaDbWordsTests
{
    /// <summary>These run on SQLite's own files, whatever the server uses.</summary>
    private static readonly string[] OnlySqlite = ["PlayersDatabase.cs", "MoveToMariaDb.cs", "MariaDbCopies.cs", "MariaDb.cs", "MariaDbTranslator.cs",
        "SqlSchema.cs", "DatabaseBackups.cs", "GameDataUpdate.cs", "TemporisHost.cs", "UnknownPackets.cs"];

    [GeneratedRegex(@"^\s*(SELECT|INSERT|UPDATE|DELETE|REPLACE|CREATE|ALTER|DROP|WITH|PRAGMA)\s", RegexOptions.CultureInvariant)]
    private static partial Regex Query();

    [GeneratedRegex(@"\b(FROM|INTO|UPDATE|JOIN|TABLE|EXISTS|ON)\s+""?(\w+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TableNamed();

    [Fact]
    public void Every_query_of_the_players_can_be_said_to_MariaDB()
    {
        var problems = new List<string>();
        int said = 0;
        foreach (var (place, sql) in Queries())
        {
            try { MariaDb.Translate(sql); said++; }
            catch (Exception ex) when (ex is NotSupportedException or ArgumentException) { problems.Add($"{place}: {ex.Message}"); }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.True(said > 600, $"Only {said} queries were found.");
    }

    /// <summary>These are only there in the middle of a migration from tables of before MariaDB.</summary>
    private static readonly string[] OnlyPassing = ["CharacterLineagesLegacy38", "CharacterLineageExperience", "HousesByCopy", "HouseChestCodesByCopy",
        "LegacyCharacterItemShortcuts"];

    /// <summary>
    /// With VULBIS_TEST_SCHEMA and VULBIS_TEST_SCHEMA_ACCOUNTS, the connection strings of a server's two databases: each query
    /// is prepared in the players', or in the accounts'.
    /// </summary>
    [Fact]
    public void MariaDB_understands_every_query()
    {
        string? schema = Environment.GetEnvironmentVariable("VULBIS_TEST_SCHEMA");
        if (string.IsNullOrEmpty(schema)) return;
        using var connection = MariaDb.NewConnection(schema);
        connection.Open();
        using var accounts = MariaDb.NewConnection(Environment.GetEnvironmentVariable("VULBIS_TEST_SCHEMA_ACCOUNTS") ?? schema);
        accounts.Open();
        string? Refused(MySqlConnection where, string text)
        {
            // MariaDB's PREPARE takes a question mark for each value.
            using var prepare = new MySqlCommand($"PREPARE one FROM '{Parameter().Replace(text, "?").Replace("'", "''")}';", where);
            try { prepare.ExecuteNonQuery(); return null; }
            catch (MySqlException ex) { return ex.Message; }
        }
        var problems = new List<string>();
        // Some tables are only made when somebody first needs them.
        foreach (var (_, sql) in Queries().Where(each => each.Sql.Contains("CREATE TABLE IF NOT EXISTS", StringComparison.Ordinal)))
            foreach (var table in MariaDb.Translate(sql).Where(each => each.Sql.StartsWith("CREATE TABLE IF NOT EXISTS", StringComparison.Ordinal)))
            {
                if (Refused(accounts, $"SELECT 1 FROM {TableNamed().Match(table.Sql["CREATE TABLE IF NOT ".Length..]).Groups[2].Value}") == null) continue;
                using var make = new MySqlCommand(table.Sql, connection);
                make.ExecuteNonQuery();
            }
        foreach (var (place, sql) in Queries())
            foreach (var statement in MariaDb.Translate(sql))
                foreach (string text in new[] { statement.Sql, statement.Otherwise ?? "" })
                {
                    if (text.Length == 0 || statement.Kind == MariaDbKind.Schema) continue;
                    if (OnlyPassing.Any(text.Contains) || Refused(connection, text) is not { } why || Refused(accounts, text) == null) continue;
                    problems.Add($"{place}: {why}\n      {text}");
                }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [GeneratedRegex(@"@\w+")]
    private static partial Regex Parameter();

    private static IEnumerable<(string Place, string Sql)> Queries()
    {
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Source(), "src", "Vulbis.Server"), "*.cs", SearchOption.AllDirectories))
        {
            if (OnlySqlite.Contains(Path.GetFileName(file))) continue;
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
            foreach (var expression in root.DescendantNodes().OfType<ExpressionSyntax>())
            {
                if (expression.Parent is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } or InterpolationSyntax) continue;
                if (TextOf(expression, root) is not { } sql || !Query().IsMatch(sql) || sql.Split(' ').Length < 4) continue;
                if (sql.Contains('\u0001') || TableNamed().Matches(sql).Any(each => PlayersDatabase.OfTheWorld.Contains(each.Groups[2].Value))) continue;
                yield return ($"{Path.GetFileName(file)}:{expression.GetLocation().GetLineSpan().StartLinePosition.Line + 1}", sql);
            }
        }
    }

    /// <summary>The text of a constant expression; what is only known when it runs comes out as a mark.</summary>
    private static string? TextOf(ExpressionSyntax expression, SyntaxNode root) => expression switch
    {
        LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } text => text.Token.ValueText,
        LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NumericLiteralExpression } number => number.Token.ValueText,
        InterpolatedStringExpressionSyntax pieces => string.Concat(pieces.Contents.Select(piece => piece is InterpolatedStringTextSyntax text
            ? text.TextToken.ValueText : Known(((InterpolationSyntax)piece).Expression, root))),
        BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } sum when TextOf(sum.Left, root) is { } left => left + (TextOf(sum.Right, root) ?? Known(sum.Right, root)),
        _ => null,
    };

    private static string Known(ExpressionSyntax value, SyntaxNode root)
    {
        if (TextOf(value, root) is { } text) return text;
        if (value is IdentifierNameSyntax name)
            foreach (var field in root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Where(each => each.Identifier.ValueText == name.Identifier.ValueText))
                if (field.Parent?.Parent is FieldDeclarationSyntax declared && declared.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && field.Initializer is { } given && TextOf(given.Value, root) is { } constant) return constant;
        return "\u0001";
    }

    private static string Source()
    {
        for (string? folder = AppContext.BaseDirectory; folder != null; folder = Path.GetDirectoryName(folder))
            if (File.Exists(Path.Combine(folder, "Vulbis.slnx"))) return folder;
        throw new DirectoryNotFoundException("The tests are not inside the repository.");
    }
}
