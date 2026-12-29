namespace DouluoDalu
{
    // 控制台命令参数解析纯规则（M7-06 卫生债⑫）。
    // 背景：Valheim Terminal.ConsoleEventArgs 的 Args 按空格切分（line.Split(' ')），含空格的 shader 名
    // （如 "Standard (Specular setup)"）会被截断；ArgsAll 保留命令名后的原始整串（含空格与引号）。
    // 本类提供 quoted 整名解析（去外层成对引号），供 dd_shaderprobe 等单查含空格名使用；纯函数离线可测。
    public static class ConsoleArgsRules
    {
        /// <summary>
        /// 去外层成对引号（"..." 或 '...'）并 trim；空/无引号原样返回 trim 结果。
        /// 例：Unquote("\"Standard (Specular setup)\"") → "Standard (Specular setup)"；
        ///     Unquote("Standard") → "Standard"；Unquote(null) → ""。
        /// </summary>
        public static string Unquote(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            if (s.Length >= 2)
            {
                char first = s[0];
                char last = s[s.Length - 1];
                if ((first == '"' && last == '"') || (first == '\'' && last == '\''))
                {
                    return s.Substring(1, s.Length - 2);
                }
            }
            return s;
        }
    }
}
