using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DouluoDalu;

// 读 v4（SkillDefV3）→ 对 desc_auto=true 行 Generate 出新描述 → 输出 TSV（skill_id \t desc），
// 供 Python 合并回 v3 源（display_desc 字段）。
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("usage: desc-refresh <repoRoot>"); return 2; }
        string root = args[0];
        string v4Path = Path.Combine(root, "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
        var result = SkillBaselineFile.Load(v4Path);
        if (!result.Ok)
        {
            Console.Error.WriteLine("v4 load fail: " + result.Status + " " + result.Error);
            return 3;
        }
        var sb = new StringBuilder();
        int count = 0;
        foreach (SkillDefV3 def in result.Defs)
        {
            if (!def.DescAuto) continue;
            string desc = SkillForgeDescription.Generate(def);
            sb.Append(def.SkillId).Append('\t').Append(desc.Replace("\r", "").Replace("\n", "\\n")).Append('\n');
            count++;
        }
        Console.Write(sb.ToString());
        Console.Error.WriteLine("desc-refresh: emitted " + count + " rows");
        return 0;
    }
}
