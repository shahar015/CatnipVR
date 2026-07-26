using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class Il
{
    public static void Dump(string dll, string typeName)
    {
        var asm = AssemblyDefinition.ReadAssembly(dll);
        foreach (var mod in asm.Modules)
        foreach (var t in mod.GetTypes())
        {
            if (!t.FullName.Contains(typeName)) continue;
            Console.WriteLine($"=== {t.FullName} ===");
            foreach (var m in t.Methods)
            {
                if (!m.HasBody) continue;
                Console.WriteLine($"-- {m.Name} --");
                foreach (var i in m.Body.Instructions)
                {
                    string op = i.Operand switch
                    {
                        MethodReference mr => $"{mr.DeclaringType.Name}::{mr.Name}",
                        TypeReference tr => tr.FullName,
                        string s => "\"" + s + "\"",
                        null => "",
                        _ => i.Operand.ToString()
                    };
                    if (i.OpCode.Code is Code.Call or Code.Callvirt or Code.Ldstr or Code.Ldtoken or Code.Newobj)
                        Console.WriteLine($"   {i.OpCode.Name,-10} {op}");
                }
            }
        }
    }
}
