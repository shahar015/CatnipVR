using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class Noop
{
    // Replaces a method body with a bare 'ret'. Used to disable MelonLoader fixes that
    // throw from inside MonoMod's detour machinery -- the suspected source of the leaked
    // lock that deadlocks all later Harmony patching.
    public static void Apply(string dll, string[] targets, string outPath)
    {
        var asm = AssemblyDefinition.ReadAssembly(dll);
        int done = 0;
        foreach (var mod in asm.Modules)
        foreach (var t in mod.GetTypes())
        foreach (var m in t.Methods)
        {
            string full = t.FullName + "::" + m.Name;
            if (!targets.Contains(full) || !m.HasBody) continue;
            if (m.ReturnType.FullName != "System.Void")
            {
                Console.WriteLine($"SKIP (non-void): {full} -> {m.ReturnType.FullName}");
                continue;
            }
            m.Body.ExceptionHandlers.Clear();
            m.Body.Variables.Clear();
            m.Body.Instructions.Clear();
            m.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Ret));
            m.Body.InitLocals = false;
            Console.WriteLine($"NOOPED: {full}");
            done++;
        }
        if (done == 0) { Console.Error.WriteLine("ERROR: no targets matched"); Environment.Exit(1); }
        asm.Write(outPath);
        Console.WriteLine($"written: {outPath}  ({done} method(s) nooped)");
    }
}
