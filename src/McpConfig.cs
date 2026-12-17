using System;
using System.IO;
using System.Text.RegularExpressions;
using JsonMap = System.Collections.Generic.Dictionary<string, object>;

namespace PinTick
{
    // Splice just the managed JSON member. Re-serializing an entire Claude profile can
    // change the representation of unrelated numbers, dates and escaped strings.
    internal static class McpConfig
    {
        private sealed class Member
        {
            public int Key, Start, End, CommaBefore, CommaAfter;
        }

        private static int Space(string s, int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            return i;
        }

        private static int EndValue(string s, int i)
        {
            int depth = 0;
            for (; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '"')
                {
                    while (++i < s.Length && s[i] != '"') if (s[i] == '\\') i++;
                }
                else if (ch == '{' || ch == '[') depth++;
                else if (ch == '}' || ch == ']')
                {
                    if (depth == 0) break;
                    depth--;
                }
                else if (ch == ',' && depth == 0) break;
            }
            return i;
        }

        private static Member Find(string s, int start, string name)
        {
            int i = Space(s, start);
            if (s[i] != '{') throw new InvalidDataException("MCP 配置需要 JSON 对象。");
            int comma = -1;
            Member match = null;
            for (i = Space(s, i + 1); s[i] != '}'; )
            {
                int key = i;
                if (s[i] != '"') throw new InvalidDataException("MCP 配置格式有误。");
                while (s[++i] != '"') if (s[i] == '\\') i++;
                var field = PinTickMcp.Json().Deserialize<string>(s.Substring(key, ++i - key));
                i = Space(s, i);
                if (s[i] != ':') throw new InvalidDataException("MCP 配置格式有误。");
                int value = Space(s, i + 1);
                i = EndValue(s, value);
                if (field == name)
                {
                    if (match != null) throw new InvalidDataException("发现重复的 MCP 配置，请先核对。");
                    match = new Member { Key = key, Start = value, End = i, CommaBefore = comma,
                        CommaAfter = s[i] == ',' ? i : -1 };
                }
                if (s[i] == '}') break;
                comma = i;
                i = Space(s, i + 1);
            }
            return match;
        }

        internal static string Json(string original, string helper, string server, bool remove)
        {
            if (remove && string.IsNullOrWhiteSpace(original)) return original;
            string s = string.IsNullOrWhiteSpace(original) ? "{}" : original;
            try
            {
                var json = PinTickMcp.Json();
                if (!(json.DeserializeObject(s) is JsonMap)) throw new InvalidDataException("客户端配置需要 JSON 对象。");
                int root = Space(s, 0);
                var servers = Find(s, root, "mcpServers");
                int start = servers == null ? root : servers.Start;
                var entry = servers == null ? null : Find(s, start, "pintick");
                if (entry == null)
                {
                    if (remove) return original;
                    string add = "\"pintick\":" + server;
                    if (servers == null) add = "\"mcpServers\":{" + add + "}";
                    if (s[Space(s, start + 1)] != '}') add += ",";
                    return s.Insert(start + 1, add);
                }
                var existing = s.Substring(entry.Start, entry.End - entry.Start).TrimEnd();
                var map = json.DeserializeObject(existing) as JsonMap;
                object command;
                if (map == null || !map.TryGetValue("command", out command) ||
                    !string.Equals(command as string, helper, StringComparison.OrdinalIgnoreCase))
                {
                    if (remove) return original;
                    throw new InvalidDataException("已有其他名为 pintick 的 MCP 服务，未覆盖。");
                }
                if (!remove)
                {
                    // Clients can reformat the JSON or add their own metadata.
                    object field;
                    var args = map.TryGetValue("args", out field) ? field as object[] : null;
                    var env = map.TryGetValue("env", out field) ? field as JsonMap : null;
                    var expected = (JsonMap)json.DeserializeObject(server);
                    if (args != null && args.Length == 1 && Equals(args[0], "--mcp") &&
                        env != null && env.TryGetValue("PINTICK_DATA_DIR", out field) &&
                        Equals(field, ((JsonMap)expected["env"])["PINTICK_DATA_DIR"])) return original;
                    return s.Remove(entry.Start, existing.Length).Insert(entry.Start, server);
                }
                int first = entry.CommaBefore < 0 ? entry.Key : entry.CommaBefore;
                int last = entry.CommaBefore < 0 && entry.CommaAfter >= 0 ? entry.CommaAfter + 1 : entry.End;
                return s.Remove(first, last - first);
            }
            catch (InvalidDataException) { throw; }
            catch (Exception) { throw new InvalidDataException("无法读取客户端的 JSON 配置，已保留原文件。"); }
        }

        // Register an independent manager row, without replacing the other servers in the profile.
        internal static string Harness(string original, string helper, string directory, bool remove)
        {
            string s = original ?? "";
            const string begin = "# PinTick MCP begin";
            const string end = "# PinTick MCP end";
            int a = s.IndexOf(begin, StringComparison.Ordinal);
            int b = s.IndexOf(end, StringComparison.Ordinal);
            if (a >= 0 || b >= 0)
            {
                if (a < 0 || b < a || a != s.LastIndexOf(begin, StringComparison.Ordinal) ||
                    b != s.LastIndexOf(end, StringComparison.Ordinal) ||
                    !s.Substring(a, b - a).Contains("id: pintick-mcp"))
                    throw new InvalidDataException("DeepSeek 的 PinTick 配置块不完整，已保留原文件。");
                int last = b + end.Length;
                if (last < s.Length && s[last] == '\r') last++;
                if (last < s.Length && s[last] == '\n') last++;
                s = s.Remove(a, last - a);
            }
            else if (remove) return original;
            if (remove) return s.Length == 0 ? "[]\n" : s;
            if (Regex.IsMatch(s, @"(?im)^\s*(?:-\s*)?(?:id:\s*['""]?pintick-mcp\b|serverName:\s*['""]?pintick\b|['""]?pintick['""]?:)"))
                throw new InvalidDataException("DeepSeek 已有同名配置，未覆盖。");
            string nl = s.Contains("\r\n") ? "\r\n" : "\n";
            var content = Regex.Replace(s, @"(?m)^[ \t]*(?:#.*|---)?\r?$", "").Trim();
            if (content == "[]") s = Regex.Replace(s, @"(?m)^[ \t]*\[\][ \t]*\r?\n?", "");
            else if (content.Length != 0 && (!content.StartsWith("- ") || Regex.IsMatch(s, @"(?m)^\.\.\.")))
                throw new InvalidDataException("DeepSeek 的配置不是常规 YAML 列表，已保留原文件。");
            if (s.Length > 0 && !s.EndsWith("\n")) s += nl;
            var json = PinTickMcp.Json();
            string block = string.Join(nl, new[] {
                begin, "- insert:", "    - id: pintick-mcp",
                "      name: '@deepseek-ai/dsh-mcp-manager/server'", "      config:",
                "        serverName: pintick", "        transport: stdio",
                "        command: " + json.Serialize(helper), "        args: [\"--mcp\"]",
                "        env:", "          PINTICK_DATA_DIR: " + json.Serialize(directory), end, ""
            });
            if (a >= 0 && original.Substring(a).StartsWith(block, StringComparison.Ordinal)) return original;
            return s + block;
        }
    }
}
