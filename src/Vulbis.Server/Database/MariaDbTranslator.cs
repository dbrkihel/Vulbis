using System.Text;

namespace Vulbis.Server.Database;

internal enum MariaDbKind
{
    /// <summary>Runs as it is.</summary>
    Plain,
    /// <summary>Writes over a row with the same key, which MariaDB counts as two.</summary>
    Replaces,
    /// <summary>Changes the row that is there, if it meets a condition; otherwise writes it.</summary>
    UpdateOrInsert,
    /// <summary>Changes the tables, not what is in them.</summary>
    Schema,
    LastInsertedId,
    /// <summary>A setting of SQLite's that MariaDB has no use for.</summary>
    Nothing,
}

/// <param name="Rows">How many rows it writes at the most, when its text says so; 0 when it does not.</param>
/// <param name="Otherwise">What runs when the first text changed nothing.</param>
/// <param name="Indexed">The columns an index is about to be made of.</param>
internal sealed record MariaDbStatement(MariaDbKind Kind, string Sql, bool Writes, int Rows = 0, string? Otherwise = null,
                                        (string Table, IReadOnlyList<string> Columns)? Indexed = null);

/// <summary>
/// Puts a query written in SQLite's words into MariaDB's. It knows what this server's queries use, not all of SQLite:
/// what it cannot say the same way it refuses, instead of letting it mean something else.
/// </summary>
internal static class MariaDbTranslator
{
    /// <summary>A text in a key or an index, which MariaDB wants with a limit.</summary>
    internal const string KeyText = "VARCHAR(191)";

    /// <summary>Compares texts byte by byte, spaces at the end included, as SQLite does.</summary>
    private const string TableOptions = " ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_nopad_bin";

    /// <summary>Columns of ours whose name means something to MariaDB. Its own words are in capitals here, and the columns are not.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal) { "Key", "Change", "Cursor", "Range", "Lines" };

    private enum Part { Space, Word, Quoted, Text, Number, Parameter, Sign }

    private readonly record struct Token(Part Part, string Text)
    {
        internal bool Is(string word) => Part is Part.Word or Part.Sign && string.Equals(Text, word, StringComparison.OrdinalIgnoreCase);
        internal bool IsName => Part is Part.Word or Part.Quoted;
        internal string Name => Part == Part.Quoted ? Text[1..^1].Replace("\"\"", "\"") : Text;
    }

    internal static IReadOnlyList<MariaDbStatement> Translate(string sql)
        => Split(Read(sql)).Select(Statement).ToArray();

    // ─── Reading ────────────────────────────────────────────────────────────────

    /// <summary>The words of a text, without spaces or comments: they are written again with one space between.</summary>
    private static List<Token> Read(string sql)
    {
        var tokens = new List<Token>();
        for (int i = 0; i < sql.Length;)
        {
            char c = sql[i];
            int from = i;
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '-' && Next(sql, i) == '-') { while (i < sql.Length && sql[i] != '\n') i++; continue; }
            if (c == '/' && Next(sql, i) == '*') { i = sql.IndexOf("*/", i + 2, StringComparison.Ordinal) is >= 0 and var end ? end + 2 : sql.Length; continue; }
            if (c is '\'' or '"')
            {
                for (i++; i < sql.Length; i++)
                    if (sql[i] == c) { if (Next(sql, i) == c) i++; else break; }
                tokens.Add(new Token(c == '"' ? Part.Quoted : Part.Text, sql[from..++i]));
            }
            else if (c is '$' or '@')
            {
                for (i++; i < sql.Length && IsLetter(sql[i]); i++) { }
                tokens.Add(new Token(Part.Parameter, "@" + sql[(from + 1)..i]));
            }
            else if (char.IsDigit(c))
            {
                for (i++; i < sql.Length && (IsLetter(sql[i]) || sql[i] == '.'); i++) { }
                tokens.Add(new Token(Part.Number, sql[from..i]));
            }
            else if (IsLetter(c))
            {
                for (i++; i < sql.Length && IsLetter(sql[i]); i++) { }
                string word = sql[from..i];
                tokens.Add(Reserved.Contains(word) ? Quoted(word) : new Token(Part.Word, word));
            }
            else
            {
                string two = i + 1 < sql.Length ? sql.Substring(i, 2) : "";
                string sign = two is "||" or "<=" or ">=" or "<>" or "!=" or "==" or "<<" or ">>" ? two : c.ToString();
                i += sign.Length;
                tokens.Add(new Token(Part.Sign, sign == "==" ? "=" : sign));
            }
        }
        return tokens;
    }

    private static char Next(string sql, int i) => i + 1 < sql.Length ? sql[i + 1] : '\0';
    private static bool IsLetter(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>The statements of a text. The ones inside a trigger belong to it.</summary>
    private static IEnumerable<List<Token>> Split(List<Token> tokens)
    {
        var one = new List<Token>();
        bool trigger = false;
        foreach (var token in tokens)
        {
            if (token.Is(";") && (!trigger || one[^1].Is("END")))
            {
                if (one.Count > 0) yield return one;
                (one, trigger) = ([], false);
                continue;
            }
            one.Add(token);
            if (one.Count <= 4 && one[0].Is("CREATE") && token.Is("TRIGGER")) trigger = true;
        }
        if (one.Count > 0) yield return one;
    }

    private static string Write(IEnumerable<Token> tokens)
    {
        var text = new StringBuilder();
        Token before = default;
        foreach (var token in tokens)
        {
            // A function's name goes right before its parenthesis: MariaDB takes it for a column otherwise.
            bool joined = text.Length == 0 || token.Text is "." or "," or ")" or "(" && before.Part == Part.Word && !Separate.Contains(before.Text)
                          || before.Text is "." or "(";
            if (!joined || token.Text == "." && before.Part == Part.Number) text.Append(' ');
            text.Append(token.Text);
            before = token;
        }
        return text.ToString();
    }

    private static readonly HashSet<string> Separate = new(StringComparer.OrdinalIgnoreCase)
        { "IN", "AND", "OR", "NOT", "WHERE", "SELECT", "VALUES", "ON", "AS", "SET", "BY", "THEN", "ELSE", "WHEN", "EXISTS", "FROM", "UNION", "ALL", "KEY", "UNIQUE" };

    // ─── Statements ─────────────────────────────────────────────────────────────

    private static MariaDbStatement Statement(List<Token> t)
    {
        if (t[0].Is("PRAGMA")) return Pragma(t);
        if (t[0].Is("CREATE") || t[0].Is("ALTER") || t[0].Is("DROP")) return Schema(t);
        if (t.Count == 4 && t[0].Is("SELECT") && t[1].Is("last_insert_rowid")) return new MariaDbStatement(MariaDbKind.LastInsertedId, "", Writes: false);
        t = Words(t);
        if (t[0].Is("SELECT") || t[0].Is("WITH")) return new MariaDbStatement(MariaDbKind.Plain, Write(t), Writes: false);
        if (t[0].Is("REPLACE")) return new MariaDbStatement(MariaDbKind.Replaces, Write(t), Writes: true, RowsOf(t));
        if (t[0].Is("UPDATE"))
        {
            // The rows are the same; how many changed is not: MariaDB also counts the ones it left as they were.
            if (t[1].Is("OR") && t[2].Is("IGNORE")) t.RemoveRange(1, 1);
            else if (t[1].Is("OR")) throw Unknown(t);
            if (FindTop(t, 0, "RETURNING") >= 0) throw Unknown(t);
        }
        if (!t[0].Is("INSERT")) return new MariaDbStatement(MariaDbKind.Plain, Write(t), Writes: true);

        if (t[1].Is("OR"))
        {
            if (t[2].Is("IGNORE")) t.RemoveRange(1, 1);
            else if (t[2].Is("REPLACE"))
            {
                t.RemoveRange(0, 2);
                return new MariaDbStatement(MariaDbKind.Replaces, Write(t), Writes: true, RowsOf(t));
            }
            else throw Unknown(t);
        }
        int conflict = Find(t, 0, "ON", "CONFLICT");
        return conflict < 0 ? new MariaDbStatement(MariaDbKind.Plain, Write(t), Writes: true) : Conflict(t, conflict);
    }

    /// <summary>What is written the same in every kind of statement but not in MariaDB's words.</summary>
    private static List<Token> Words(List<Token> t)
    {
        var said = new List<Token>(t.Count);
        for (int i = 0; i < t.Count; i++)
        {
            var token = t[i];
            bool called = i + 1 < t.Count && t[i + 1].Text == "(" && token.Part == Part.Word && (i == 0 || t[i - 1].Text != ".");
            string word = token.Part == Part.Word ? token.Text.ToLowerInvariant() : "";
            if (called && word is "max" or "min" && TopCommas(t, i + 1) > 0) token = Word(word == "max" ? "GREATEST" : "LEAST");
            else if (called && word == "length") token = Word("CHAR_LENGTH");
            else if (called && word == "json_extract") token = Word("JSON_VALUE");
            else if (called && word == "json") token = Word("JSON_COMPACT");
            else if (called && word == "last_insert_rowid") token = Word("LAST_INSERT_ID");
            else if (called && word == "pragma_table_info" && t[i + 2].Part == Part.Text)
            {
                said.AddRange(Read($"(SELECT COLUMN_NAME AS name FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = {t[i + 2].Text}) AS p"));
                i += 3;
                continue;
            }
            else if (called && word is "typeof" or "json_each" or "changes" or "strftime" or "pragma_table_info" or "printf") throw Unknown(t);
            else if (word == "integer" && i > 0 && t[i - 1].Is("AS") && i + 1 < t.Count && t[i + 1].Text == ")") token = Word("SIGNED");
            else if (word == "text" && i > 0 && t[i - 1].Is("AS") && i + 1 < t.Count && t[i + 1].Text == ")") token = Word("CHAR");
            else if (word is "nocase" or "glob") throw Unknown(t);
            else if (word == "sqlite_master")
            {
                said.AddRange(Read("(SELECT 'table' AS type, TABLE_NAME AS name, TABLE_NAME AS tbl_name FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE())"));
                bool named = i + 1 < t.Count && t[i + 1].Part == Part.Word && !t[i + 1].Is("WHERE") && !t[i + 1].Is("ORDER") && !t[i + 1].Is("JOIN");
                if (!named) said.Add(Word("sqlite_master"));
                continue;
            }
            said.Add(token);
        }
        return said;
    }

    /// <summary>INSERT ... ON CONFLICT: the row may already be there.</summary>
    private static MariaDbStatement Conflict(List<Token> t, int conflict)
    {
        var insert = t.GetRange(0, conflict);
        int at = conflict + 2;
        var keys = new List<string>();
        if (t[at].Text == "(")
        {
            int end = Closing(t, at);
            keys = Pieces(t, at + 1, end).Select(piece => piece[0].Name).ToList();
            at = end + 1;
        }
        if (!t[at].Is("DO")) throw Unknown(t);
        // «WHERE true» is how SQLite tells the condition of a SELECT from the ON of a join.
        if (t[at + 1].Is("NOTHING"))
        {
            insert.Insert(1, Word("IGNORE"));
            return new MariaDbStatement(MariaDbKind.Plain, Write(insert.Concat(t.Skip(at + 2))), Writes: true);
        }

        at += 3; // DO UPDATE SET
        int where = FindTop(t, at, "WHERE"), returning = FindTop(t, at, "RETURNING");
        int ends = where >= 0 ? where : returning >= 0 ? returning : t.Count;
        var set = Pieces(t, at, ends).Select(piece => (Column: piece[0].Name, Value: piece.Skip(2).ToList())).ToList();
        if (where >= 0)
        {
            if (returning >= 0 || keys.Count == 0) throw Unknown(t);
            return Conditional(t, insert, keys, set, t.GetRange(where + 1, t.Count - where - 1));
        }

        // MariaDB gives the columns their new values one after another: one that is read has to be read before it changes.
        for (int i = 0; i < set.Count; i++)
            for (int j = i + 1; j < set.Count; j++)
                if (ReadsOld(set[j].Value, set[i].Column))
                {
                    if (ReadsOld(set[i].Value, set[j].Column)) throw Unknown(t);
                    var moved = set[j];
                    set.RemoveAt(j);
                    set.Insert(i, moved);
                    i = -1;
                    break;
                }

        var all = new List<Token>(insert);
        all.AddRange([Word("ON"), Word("DUPLICATE"), Word("KEY"), Word("UPDATE")]);
        for (int i = 0; i < set.Count; i++)
        {
            if (i > 0) all.Add(Sign(","));
            all.AddRange([Quoted(set[i].Column), Sign("=")]);
            all.AddRange(Excluded(set[i].Value, column => [Word("VALUES"), Sign("("), Quoted(column), Sign(")")]));
        }
        if (returning >= 0) all.AddRange(t.Skip(returning));
        return new MariaDbStatement(MariaDbKind.Replaces, Write(all), Writes: true, RowsOf(insert));
    }

    /// <summary>MariaDB has no condition there, so the row that is there is changed first, by its key and the condition.</summary>
    private static MariaDbStatement Conditional(List<Token> t, List<Token> insert, List<string> keys,
                                                List<(string Column, List<Token> Value)> set, List<Token> condition)
    {
        int open = insert.FindIndex(token => token.Text == "(");
        string table = insert[open - 1].Name;
        int close = Closing(insert, open);
        if (!insert[close + 1].Is("VALUES") || RowsOf(insert) != 1) throw Unknown(t);
        var columns = Pieces(insert, open + 1, close).Select(piece => piece[0].Name).ToList();
        var values = Pieces(insert, close + 3, Closing(insert, close + 2)).ToList();
        IReadOnlyList<Token> Given(string column)
        {
            int index = columns.FindIndex(each => string.Equals(each, column, StringComparison.OrdinalIgnoreCase));
            return index < 0 ? throw Unknown(t) : [Sign("("), .. values[index], Sign(")")];
        }

        var update = new List<Token> { Word("UPDATE"), Quoted(table), Word("SET") };
        for (int i = 0; i < set.Count; i++)
        {
            if (i > 0) update.Add(Sign(","));
            update.AddRange([Quoted(set[i].Column), Sign("=")]);
            update.AddRange(Excluded(set[i].Value, Given));
        }
        update.Add(Word("WHERE"));
        foreach (string key in keys) { update.AddRange([Quoted(key), Sign("=")]); update.AddRange(Given(key)); update.Add(Word("AND")); }
        update.Add(Sign("("));
        update.AddRange(Excluded(condition, Given));
        update.Add(Sign(")"));
        return new MariaDbStatement(MariaDbKind.UpdateOrInsert, Write(update), Writes: true, 1, Write(insert));
    }

    /// <summary>Puts something else where the text says excluded.Column, the value that was going to be written.</summary>
    private static IEnumerable<Token> Excluded(List<Token> t, Func<string, IReadOnlyList<Token>> value)
    {
        for (int i = 0; i < t.Count; i++)
        {
            if (!t[i].Is("excluded")) { yield return t[i]; continue; }
            foreach (var token in value(t[i + 2].Name)) yield return token;
            i += 2;
        }
    }

    private static bool ReadsOld(List<Token> value, string column)
    {
        for (int i = 0; i < value.Count; i++)
            if (value[i].IsName && string.Equals(value[i].Name, column, StringComparison.OrdinalIgnoreCase)
                && !(i >= 2 && value[i - 1].Text == "." && value[i - 2].Is("excluded"))) return true;
        return false;
    }

    private static MariaDbStatement Pragma(List<Token> t)
    {
        if (!t[1].Is("table_info")) return new MariaDbStatement(MariaDbKind.Nothing, "", Writes: false);
        string table = t[3].Name.Replace("'", "''");
        return new MariaDbStatement(MariaDbKind.Plain,
            "SELECT ORDINAL_POSITION - 1 AS cid, COLUMN_NAME AS name, DATA_TYPE AS type, IS_NULLABLE = 'NO' AS \"notnull\", COLUMN_DEFAULT AS dflt_value, " +
            "COLUMN_KEY = 'PRI' AS pk FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() " +
            $"AND TABLE_NAME = '{table}' AND EXTRA NOT LIKE '%INVISIBLE%' ORDER BY ORDINAL_POSITION", Writes: false);
    }

    // ─── Tables ─────────────────────────────────────────────────────────────────

    private static MariaDbStatement Schema(List<Token> t)
    {
        int open = t.FindIndex(token => token.Text == "(");
        if (t[0].Is("CREATE") && t.Take(4).Any(token => token.Is("TRIGGER")))
        {
            int begin = t.FindIndex(token => token.Is("BEGIN"));
            t.InsertRange(begin, [Word("FOR"), Word("EACH"), Word("ROW")]);
            return Changes(Write(Words(t)));
        }
        if (t[0].Is("CREATE") && t.Take(3).Any(token => token.Is("INDEX"))) return Index(t);
        if (t[0].Is("CREATE") && open > 0) return Changes(Table(t, open));
        // ALTER and DROP: only the types have another name.
        return Changes(Write(t.Select(token => token.Is("INTEGER") ? Word("BIGINT") : token.Is("TEXT") ? Word("LONGTEXT") : token.Is("REAL") ? Word("DOUBLE") : token)));
    }

    private static MariaDbStatement Changes(string sql) => new(MariaDbKind.Schema, sql, Writes: true);

    private static string Table(List<Token> t, int open)
    {
        int close = Closing(t, open);
        // STRICT is how MariaDB always is: a column only takes its own type.
        if (t.Count > close + 1 && !(t.Count == close + 2 && t[^1].Is("STRICT"))) throw Unknown(t);
        var lines = Pieces(t, open + 1, close).ToList();

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            int parenthesis = line.FindIndex(token => token.Text == "(");
            if ((line[0].Is("PRIMARY") || line[0].Is("UNIQUE") || line[0].Is("FOREIGN")) && parenthesis > 0)
                keys.UnionWith(Pieces(line, parenthesis + 1, Closing(line, parenthesis)).Select(piece => piece[0].Name));
            else if (line.Any(token => token.Is("PRIMARY") || token.Is("UNIQUE"))) keys.Add(line[0].Name);
        }

        var ruled = lines.SelectMany(line => line.SkipWhile(token => !token.Is("CHECK"))).Where(token => token.IsName).Select(token => token.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool numbered = false;
        var written = new List<string>();
        foreach (var line in lines)
        {
            if (line[0].Is("PRIMARY") || line[0].Is("UNIQUE") || line[0].Is("CHECK") || line[0].Is("FOREIGN") || line[0].Is("CONSTRAINT"))
            {
                written.Add(Write(WithoutTypeof(line)));
                continue;
            }
            var column = new List<Token> { Quoted(line[0].Name) };
            var rest = WithoutTypeof(line.Skip(1).ToList());
            if (rest.Count > 0 && rest[0].Is("INTEGER"))
            {
                rest[0] = Word("BIGINT");
                int primary = Find(rest, 0, "PRIMARY", "KEY");
                if (primary >= 0)
                {
                    // SQLite gives the next number to whoever brings none. MariaDB does not where a rule reads the number:
                    // those are somebody's number already, and one that is missing is an error there.
                    numbered = true;
                    rest.RemoveAll(token => token.Is("AUTOINCREMENT"));
                    if (!ruled.Contains(line[0].Name)) rest.Insert(primary, Word("AUTO_INCREMENT"));
                }
            }
            else if (rest.Count > 0 && rest[0].Is("TEXT")) rest[0] = Word(keys.Contains(line[0].Name) ? KeyText : "LONGTEXT");
            else if (rest.Count > 0 && rest[0].Is("REAL")) rest[0] = Word("DOUBLE");
            else if (rest.Count > 0 && rest[0].Is("BLOB")) rest[0] = Word("LONGBLOB");
            else throw Unknown(t);
            written.Add(Write(column.Concat(rest)));
        }
        // SQLite numbers the rows of every table as they arrive, and some queries give them back in that order.
        if (!numbered) written.Add("\"rowid\" BIGINT NOT NULL AUTO_INCREMENT INVISIBLE UNIQUE");
        return Write(t.Take(open)) + " (" + string.Join(", ", written) + ")" + TableOptions;
    }

    /// <summary>MariaDB's columns only take their own type, so there is nothing to ask.</summary>
    private static List<Token> WithoutTypeof(List<Token> t)
    {
        var said = new List<Token>();
        for (int i = 0; i < t.Count; i++)
        {
            if (!t[i].Is("typeof")) { said.Add(t[i]); continue; }
            said.Add(new Token(Part.Number, "1 = 1"));
            i = Closing(t, i + 1) + 2; // typeof ( X ) = 'integer'
        }
        return Words(said);
    }

    private static MariaDbStatement Index(List<Token> t)
    {
        int on = t.FindIndex(token => token.Is("ON")), open = on + 2, close = Closing(t, open);
        string table = t[on + 1].Name, name = t[on - 1].Name;
        var columns = Pieces(t, open + 1, close).Select(piece => piece[0].Name).ToList();
        string list = string.Join(", ", columns.Select(each => $"\"{each}\""));
        int where = Find(t, close, "WHERE");
        if (where < 0) return Changes(Write(t.Take(on)) + $" ON \"{table}\" ({list})") with { Indexed = (table, columns) };

        // A rule for some rows only: the rest have nothing in a hidden column, and nothing never repeats.
        var said = Write(Words(t.Skip(where + 1).ToList()));
        bool unique = t[1].Is("UNIQUE");
        return Changes($"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{name}_rule\" TINYINT AS (IF({said}, 1, NULL)) PERSISTENT INVISIBLE, " +
                       $"ADD {(unique ? "UNIQUE " : "")}INDEX IF NOT EXISTS \"{name}\" ({list}, \"{name}_rule\")") with { Indexed = (table, columns) };
    }

    // ─── Tools ──────────────────────────────────────────────────────────────────

    private static Token Word(string text) => new(Part.Word, text);
    private static Token Sign(string text) => new(Part.Sign, text);
    private static Token Quoted(string name) => new(Part.Quoted, "\"" + name.Replace("\"", "\"\"") + "\"");

    private static int Closing(List<Token> t, int open)
    {
        int depth = 0;
        for (int i = open; i < t.Count; i++)
        {
            if (t[i].Text == "(") depth++;
            else if (t[i].Text == ")" && --depth == 0) return i;
        }
        throw Unknown(t);
    }

    private static int TopCommas(List<Token> t, int open) => Pieces(t, open + 1, Closing(t, open)).Count() - 1;

    /// <summary>What there is between two places, cut at the commas that are not inside a parenthesis.</summary>
    private static IEnumerable<List<Token>> Pieces(List<Token> t, int from, int to)
    {
        var piece = new List<Token>();
        int depth = 0;
        for (int i = from; i < to; i++)
        {
            if (t[i].Text == "(") depth++;
            else if (t[i].Text == ")") depth--;
            if (depth == 0 && t[i].Text == ",") { yield return piece; piece = []; }
            else piece.Add(t[i]);
        }
        if (piece.Count > 0) yield return piece;
    }

    private static int Find(List<Token> t, int from, params string[] words)
    {
        for (int i = from; i + words.Length <= t.Count; i++)
            if (words.Select((word, k) => t[i + k].Is(word)).All(same => same)) return i;
        return -1;
    }

    private static int FindTop(List<Token> t, int from, string word)
    {
        int depth = 0;
        for (int i = from; i < t.Count; i++)
        {
            if (t[i].Text == "(") depth++;
            else if (t[i].Text == ")") depth--;
            else if (depth == 0 && t[i].Is(word)) return i;
        }
        return -1;
    }

    /// <summary>How many rows an INSERT ... VALUES has; 0 for one that takes them from a query.</summary>
    private static int RowsOf(List<Token> t)
    {
        int values = FindTop(t, 0, "VALUES");
        return values < 0 ? 0 : Pieces(t, values + 1, t.Count).Count();
    }

    private static NotSupportedException Unknown(List<Token> t) => new($"MariaDB has no such words, and they have no translation yet: {Write(t)}");
}
