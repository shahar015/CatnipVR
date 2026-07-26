using Mono.Cecil;

internal static class Refs
{
    public static void Dump(string dll)
    {
        var asm = AssemblyDefinition.ReadAssembly(dll);
        var names = new[] { "set_LogSuccess", "set_UnityVersion", "set_DetourProvider", "set_Interfaces", "set_InterfacesResolver" };
        foreach (var mod in asm.Modules)
        {
            foreach (var mr in mod.GetMemberReferences())
            {
                if (!names.Contains(mr.Name)) continue;
                string ret = mr is MethodReference m ? m.ReturnType.FullName : "?";
                bool hasModreq = ret.Contains("modreq");
                Console.WriteLine($"{(hasModreq ? "HAS-MODREQ " : "PLAIN      ")}  {mr.DeclaringType.FullName}::{mr.Name}  ret={ret}");
            }
        }
    }
}
