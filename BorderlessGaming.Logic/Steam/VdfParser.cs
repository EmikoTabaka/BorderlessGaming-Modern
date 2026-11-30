// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BorderlessGaming.Logic.Steam
{
    public sealed class VdfNode
    {
        public string Value { get; set; }
        public Dictionary<string, VdfNode> Children { get; } = new Dictionary<string, VdfNode>(StringComparer.OrdinalIgnoreCase);
        public bool IsSection => Value == null;

        public VdfNode GetSection(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }
            return Children.TryGetValue(key, out VdfNode node) && node.IsSection ? node : null;
        }

        public string GetString(string key, string defaultValue = "")
        {
            if (string.IsNullOrEmpty(key))
            {
                return defaultValue;
            }
            return Children.TryGetValue(key, out VdfNode node) && node.Value != null
                ? node.Value
                : defaultValue;
        }

        public int GetInt(string key, int defaultValue = 0)
        {
            string raw = GetString(key, null);
            return int.TryParse(raw, out int parsed) ? parsed : defaultValue;
        }
    }

    /// <summary>
    /// Recursive Valve KeyValues (VDF / ACF) tokenizer and parser.
    /// </summary>
    public static class VdfParser
    {
        private enum TokenKind
        {
            String,
            OpenBrace,
            CloseBrace
        }

        private struct Token
        {
            public TokenKind Kind;
            public string Value;
        }

        public static VdfNode ParseFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return new VdfNode();
            }

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            string content = reader.ReadToEnd();
            return Parse(content);
        }

        public static VdfNode Parse(string content)
        {
            var root = new VdfNode();
            if (string.IsNullOrEmpty(content))
            {
                return root;
            }

            List<Token> tokens = Tokenize(content);
            int index = 0;
            ParseSection(tokens, ref index, root);
            return root;
        }

        private static void ParseSection(List<Token> tokens, ref int index, VdfNode target)
        {
            while (index < tokens.Count)
            {
                Token current = tokens[index];
                if (current.Kind == TokenKind.CloseBrace)
                {
                    index++;
                    return;
                }

                if (current.Kind != TokenKind.String)
                {
                    index++;
                    continue;
                }

                string key = current.Value;
                index++;

                if (index >= tokens.Count)
                {
                    break;
                }

                Token next = tokens[index];
                if (next.Kind == TokenKind.OpenBrace)
                {
                    index++;
                    var childSection = new VdfNode();
                    ParseSection(tokens, ref index, childSection);
                    target.Children[key] = childSection;
                }
                else if (next.Kind == TokenKind.String)
                {
                    index++;
                    target.Children[key] = new VdfNode { Value = next.Value };
                }
                else if (next.Kind == TokenKind.CloseBrace)
                {
                    index++;
                    return;
                }
            }
        }

        private static List<Token> Tokenize(string input)
        {
            var tokens = new List<Token>();
            int i = 0;
            int len = input.Length;

            while (i < len)
            {
                char c = input[i];

                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }

                // Skip line comments // ...
                if (c == '/' && i + 1 < len && input[i + 1] == '/')
                {
                    i += 2;
                    while (i < len && input[i] != '\n' && input[i] != '\r')
                    {
                        i++;
                    }
                    continue;
                }

                if (c == '{')
                {
                    tokens.Add(new Token { Kind = TokenKind.OpenBrace });
                    i++;
                    continue;
                }

                if (c == '}')
                {
                    tokens.Add(new Token { Kind = TokenKind.CloseBrace });
                    i++;
                    continue;
                }

                if (c == '"')
                {
                    i++;
                    var sb = new StringBuilder();
                    while (i < len)
                    {
                        char ch = input[i];
                        if (ch == '\\' && i + 1 < len)
                        {
                            char esc = input[i + 1];
                            switch (esc)
                            {
                                case 'n': sb.Append('\n'); break;
                                case 'r': sb.Append('\r'); break;
                                case 't': sb.Append('\t'); break;
                                case '\\': sb.Append('\\'); break;
                                case '"': sb.Append('"'); break;
                                default: sb.Append(esc); break;
                            }
                            i += 2;
                            continue;
                        }

                        if (ch == '"')
                        {
                            i++;
                            break;
                        }

                        sb.Append(ch);
                        i++;
                    }

                    tokens.Add(new Token { Kind = TokenKind.String, Value = sb.ToString() });
                    continue;
                }

                // Unquoted token
                var unquoted = new StringBuilder();
                while (i < len)
                {
                    char ch = input[i];
                    if (char.IsWhiteSpace(ch) || ch == '{' || ch == '}' || ch == '"')
                    {
                        break;
                    }
                    if (ch == '/' && i + 1 < len && input[i + 1] == '/')
                    {
                        break;
                    }
                    unquoted.Append(ch);
                    i++;
                }

                if (unquoted.Length > 0)
                {
                    tokens.Add(new Token { Kind = TokenKind.String, Value = unquoted.ToString() });
                }
            }

            return tokens;
        }
    }
}
