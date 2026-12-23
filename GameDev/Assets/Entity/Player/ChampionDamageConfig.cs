using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Game.Entity.Player
{
    /// <summary>
    /// Cấu hình sát thương JSON dùng chung cho mọi tướng (tương tự Hsin-config.json).
    /// Hỗ trợ cú pháp ngắn gọn trực quan như:
    /// {
    ///   "attack1": "100% ad",
    ///   "attack2": "170% ad",
    ///   "spell1": "200% ad",
    ///   "spell2": "40 + 35% ad",
    ///   "spell3": "225% ad magic"
    /// }
    /// Hỗ trợ các chỉ số: ad, ap, hp/maxHp, armor, magicArmor, số cố định (flat),
    /// kết hợp dấu + / -, và tùy chọn loại sát thương (physical/phys, magical/magic, true).
    /// </summary>
    public sealed class ChampionDamageConfig
    {
        public enum StatKind
        {
            Flat = 0,
            Ad = 1,
            Ap = 2,
            MaxHp = 3,
            Armor = 4,
            MagicArmor = 5
        }

        public readonly struct DamageTerm
        {
            public readonly StatKind Stat;
            public readonly float Value; // Nếu Flat thì là sát thương cố định; nếu stat thì là hệ số nhân (vd 200% = 2.0f)

            public DamageTerm(StatKind stat, float value)
            {
                Stat = stat;
                Value = value;
            }
        }

        public sealed class DamageFormula
        {
            public string RawFormula { get; }
            public DamageTerm[] Terms { get; }
            public bool HasExplicitDamageType { get; }
            public PlayerDamageType ExplicitDamageType { get; }

            public DamageFormula(string rawFormula, DamageTerm[] terms, bool hasExplicitType, PlayerDamageType explicitType)
            {
                RawFormula = rawFormula ?? string.Empty;
                Terms = terms ?? Array.Empty<DamageTerm>();
                HasExplicitDamageType = hasExplicitType;
                ExplicitDamageType = explicitType;
            }

            public int Evaluate(PlayerStatsDefinition stats)
            {
                if (Terms.Length == 0)
                    return 0;

                float total = 0f;
                for (int i = 0; i < Terms.Length; i++)
                {
                    DamageTerm term = Terms[i];
                    switch (term.Stat)
                    {
                        case StatKind.Flat:
                            total += term.Value;
                            break;
                        case StatKind.Ad:
                            total += (stats != null ? stats.ad : 0) * term.Value;
                            break;
                        case StatKind.Ap:
                            total += (stats != null ? stats.ap : 0) * term.Value;
                            break;
                        case StatKind.MaxHp:
                            total += (stats != null ? stats.hp : 0) * term.Value;
                            break;
                        case StatKind.Armor:
                            total += (stats != null ? stats.armor : 0) * term.Value;
                            break;
                        case StatKind.MagicArmor:
                            total += (stats != null ? stats.magicArmor : 0) * term.Value;
                            break;
                    }
                }

                return Mathf.Max(0, Mathf.RoundToInt(total));
            }
        }

        private readonly Dictionary<string, DamageFormula> formulas = new Dictionary<string, DamageFormula>(StringComparer.OrdinalIgnoreCase);

        public int EntryCount => formulas.Count;

        public static ChampionDamageConfig Parse(string jsonText)
        {
            var config = new ChampionDamageConfig();
            if (string.IsNullOrWhiteSpace(jsonText))
                return config;

            Dictionary<string, string> rawEntries = ParseFlatJsonObject(jsonText);
            foreach (KeyValuePair<string, string> kv in rawEntries)
            {
                if (string.IsNullOrWhiteSpace(kv.Key))
                    continue;
                string normalizedKey = NormalizeAbilityKey(kv.Key);
                DamageFormula formula = ParseFormula(kv.Value);
                config.formulas[kv.Key.Trim()] = formula;
                if (!string.IsNullOrEmpty(normalizedKey) && !config.formulas.ContainsKey(normalizedKey))
                    config.formulas[normalizedKey] = formula;
            }

            return config;
        }

        public bool TryGetFormula(string abilityKey, out DamageFormula formula)
        {
            formula = null;
            if (string.IsNullOrWhiteSpace(abilityKey) || formulas.Count == 0)
                return false;

            string trimmed = abilityKey.Trim();
            if (formulas.TryGetValue(trimmed, out formula))
                return true;

            string normalized = NormalizeAbilityKey(trimmed);
            return !string.IsNullOrEmpty(normalized) && formulas.TryGetValue(normalized, out formula);
        }

        public bool TryEvaluate(
            string abilityKey,
            PlayerStatsDefinition stats,
            out int rawDamage,
            out PlayerDamageType resolvedType,
            PlayerDamageType defaultType = PlayerDamageType.Physical)
        {
            if (TryGetFormula(abilityKey, out DamageFormula formula) && formula != null)
            {
                rawDamage = formula.Evaluate(stats);
                resolvedType = formula.HasExplicitDamageType ? formula.ExplicitDamageType : defaultType;
                return true;
            }

            rawDamage = 0;
            resolvedType = defaultType;
            return false;
        }

        public static string NormalizeAbilityKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return string.Empty;

            var sb = new StringBuilder(key.Length);
            for (int i = 0; i < key.Length; i++)
            {
                char c = key[i];
                if (char.IsLetterOrDigit(c))
                    sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Phân tích công thức sát thương dạng "200% ad", "170%ad", "50 + 120% ap + 40% ad", "225% ad magic", "150".
        /// </summary>
        public static DamageFormula ParseFormula(string expression)
        {
            if (string.IsNullOrWhiteSpace(expression))
                return new DamageFormula(string.Empty, Array.Empty<DamageTerm>(), false, PlayerDamageType.Physical);

            string working = expression.Trim();
            bool hasExplicitType = false;
            PlayerDamageType explicitType = PlayerDamageType.Physical;

            // Tách hậu tố loại sát thương tùy chọn ở cuối chuỗi (vd: "225% ad magic", "200% ad physical", "150 true")
            working = StripTrailingDamageType(working, ref hasExplicitType, ref explicitType);

            var terms = new List<DamageTerm>(4);
            int idx = 0;
            int len = working.Length;
            float sign = 1f;

            while (idx < len)
            {
                SkipWhitespace(working, ref idx);
                if (idx >= len) break;

                char c = working[idx];
                if (c == '+')
                {
                    sign = 1f;
                    idx++;
                    continue;
                }
                if (c == '-')
                {
                    sign = -1f;
                    idx++;
                    continue;
                }

                // Đọc phần số (hỗ trợ cả dấu '.' hoặc ',')
                int numStart = idx;
                bool hasDigit = false;
                while (idx < len && (char.IsDigit(working[idx]) || working[idx] == '.' || working[idx] == ','))
                {
                    if (char.IsDigit(working[idx])) hasDigit = true;
                    idx++;
                }

                if (!hasDigit)
                {
                    // Bỏ qua token chữ không hợp lệ để không lặp vô hạn
                    while (idx < len && working[idx] != '+' && working[idx] != '-')
                        idx++;
                    sign = 1f;
                    continue;
                }

                string numToken = working.Substring(numStart, idx - numStart).Replace(',', '.');
                if (!float.TryParse(numToken, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedNumber))
                {
                    sign = 1f;
                    continue;
                }

                SkipWhitespace(working, ref idx);
                bool isPercent = false;
                if (idx < len && working[idx] == '%')
                {
                    isPercent = true;
                    idx++;
                    SkipWhitespace(working, ref idx);
                }

                // Cho phép dấu '*' tùy chọn giữa số và chỉ số (vd "2.0 * ad")
                if (idx < len && (working[idx] == '*' || working[idx] == 'x' || working[idx] == 'X'))
                {
                    // Chỉ bỏ qua 'x' nếu theo sau bởi khoảng trắng hoặc tên stat
                    int peek = idx + 1;
                    SkipWhitespace(working, ref peek);
                    if (peek < len && char.IsLetter(working[peek]))
                    {
                        idx = peek;
                    }
                }

                // Đọc tên stat (nếu có)
                int statStart = idx;
                while (idx < len && (char.IsLetter(working[idx]) || working[idx] == '_'))
                    idx++;

                string statToken = idx > statStart ? working.Substring(statStart, idx - statStart).Trim().ToLowerInvariant() : string.Empty;

                if (TryParseStatKind(statToken, out StatKind statKind))
                {
                    float multiplier = isPercent ? (parsedNumber * 0.01f) : parsedNumber;
                    terms.Add(new DamageTerm(statKind, sign * multiplier));
                }
                else
                {
                    // Nếu sau số có token loại sát thương như "150 true" / "200 magic"
                    if (!string.IsNullOrEmpty(statToken) && TryParseDamageTypeKeyword(statToken, out PlayerDamageType inlineType))
                    {
                        hasExplicitType = true;
                        explicitType = inlineType;
                    }
                    terms.Add(new DamageTerm(StatKind.Flat, sign * parsedNumber));
                }

                sign = 1f;
            }

            return new DamageFormula(expression, terms.ToArray(), hasExplicitType, explicitType);
        }

        private static string StripTrailingDamageType(string text, ref bool hasExplicitType, ref PlayerDamageType explicitType)
        {
            string trimmed = text.TrimEnd();
            int lastSpace = trimmed.LastIndexOf(' ');
            if (lastSpace <= 0)
                return trimmed;

            string lastWord = trimmed.Substring(lastSpace + 1).Trim().ToLowerInvariant();
            if (TryParseDamageTypeKeyword(lastWord, out PlayerDamageType parsedType))
            {
                hasExplicitType = true;
                explicitType = parsedType;
                return trimmed.Substring(0, lastSpace).TrimEnd();
            }

            return trimmed;
        }

        private static bool TryParseDamageTypeKeyword(string token, out PlayerDamageType damageType)
        {
            switch (token)
            {
                case "physical":
                case "phys":
                case "vatly":
                    damageType = PlayerDamageType.Physical;
                    return true;
                case "magical":
                case "magic":
                case "phep":
                    damageType = PlayerDamageType.Magical;
                    return true;
                case "true":
                case "truedmg":
                case "chuan":
                    damageType = PlayerDamageType.True;
                    return true;
                default:
                    damageType = PlayerDamageType.Physical;
                    return false;
            }
        }

        private static bool TryParseStatKind(string token, out StatKind statKind)
        {
            switch (token)
            {
                case "ad":
                case "atk":
                case "attack":
                    statKind = StatKind.Ad;
                    return true;
                case "ap":
                case "sp":
                    statKind = StatKind.Ap;
                    return true;
                case "hp":
                case "maxhp":
                case "health":
                    statKind = StatKind.MaxHp;
                    return true;
                case "armor":
                case "armour":
                case "def":
                    statKind = StatKind.Armor;
                    return true;
                case "magicarmor":
                case "mr":
                case "magicresist":
                    statKind = StatKind.MagicArmor;
                    return true;
                default:
                    statKind = StatKind.Flat;
                    return false;
            }
        }

        private static void SkipWhitespace(string s, ref int idx)
        {
            while (idx < s.Length && char.IsWhiteSpace(s[idx]))
                idx++;
        }

        /// <summary>
        /// Bộ phân tích JSON phẳng không phụ thuộc thư viện ngoài cho object dạng `{ "key": "value", "key2": 120 }`
        /// (hỗ trợ cả JSON chuẩn lẫn key/value không ngoặc kép nếu người chỉnh tay viết nhanh như `{ spell1: 200% ad }`).
        /// </summary>
        private static Dictionary<string, string> ParseFlatJsonObject(string json)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int idx = 0;
            int len = json.Length;

            while (idx < len && json[idx] != '{') idx++;
            if (idx >= len) return result;
            idx++; // skip '{'

            while (idx < len)
            {
                SkipWhitespaceAndCommas(json, ref idx);
                if (idx >= len || json[idx] == '}')
                    break;

                string key = ReadToken(json, ref idx, stopAtColon: true);
                SkipWhitespace(json, ref idx);
                if (idx >= len || json[idx] != ':')
                    break;
                idx++; // skip ':'

                SkipWhitespace(json, ref idx);
                if (idx >= len)
                    break;

                // Bỏ qua object/array lồng nhau nếu có
                if (json[idx] == '{' || json[idx] == '[')
                {
                    SkipNestedBlock(json, ref idx);
                    continue;
                }

                string val = ReadToken(json, ref idx, stopAtColon: false);
                if (!string.IsNullOrWhiteSpace(key))
                    result[key.Trim()] = val.Trim();
            }

            return result;
        }

        private static void SkipWhitespaceAndCommas(string s, ref int idx)
        {
            while (idx < s.Length && (char.IsWhiteSpace(s[idx]) || s[idx] == ','))
                idx++;
        }

        private static string ReadToken(string s, ref int idx, bool stopAtColon)
        {
            if (idx >= s.Length)
                return string.Empty;

            if (s[idx] == '"' || s[idx] == '\'')
            {
                char quote = s[idx++];
                var sb = new StringBuilder();
                while (idx < s.Length)
                {
                    char c = s[idx++];
                    if (c == '\\' && idx < s.Length)
                    {
                        sb.Append(s[idx++]);
                        continue;
                    }
                    if (c == quote)
                        break;
                    sb.Append(c);
                }
                return sb.ToString();
            }

            int start = idx;
            while (idx < s.Length)
            {
                char c = s[idx];
                if (stopAtColon && c == ':') break;
                if (!stopAtColon && (c == ',' || c == '}' || c == '\r' || c == '\n')) break;
                idx++;
            }
            return s.Substring(start, idx - start).Trim();
        }

        private static void SkipNestedBlock(string s, ref int idx)
        {
            char open = s[idx];
            char close = open == '{' ? '}' : ']';
            int depth = 0;
            bool inString = false;
            while (idx < s.Length)
            {
                char c = s[idx++];
                if (c == '"' && (idx < 2 || s[idx - 2] != '\\'))
                    inString = !inString;
                if (inString) continue;
                if (c == open) depth++;
                else if (c == close)
                {
                    depth--;
                    if (depth <= 0) break;
                }
            }
        }
    }
}
