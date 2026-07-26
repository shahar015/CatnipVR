using Mono.Cecil;

if (args.Length > 3 && args[1] == "--noop") { Noop.Apply(args[0], args[2].Split(','), args[3]); return; }
if (args.Length > 2 && args[1] == "--il") { Il.Dump(args[0], args[2]); return; }
if (args.Length > 1 && args[1] == "--refs") { Refs.Dump(args[0]); return; }

string path = args[0];
bool fix = args.Length > 1 && args[1] == "--fix";
string outPath = args.Length > 2 ? args[2] : null;

var asm = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { ReadWrite = fix });
int changed = 0;

foreach (var mod in asm.Modules)
foreach (var type in mod.GetTypes())
foreach (var m in type.Methods)
{
    var rt = m.MethodReturnType.ReturnType;
    if (rt is RequiredModifierType rmt)
    {
        bool init = rmt.ModifierType.FullName.Contains("IsExternalInit");
        Console.WriteLine($"{(init ? "INIT-SETTER" : "modreq     ")}  {type.FullName}::{m.Name}  ret={rt.FullName}");
        if (fix && init)
        {
            m.MethodReturnType.ReturnType = rmt.ElementType;
            changed++;
        }
    }
}

Console.WriteLine($"\ntotal modreq-return methods touched: {changed}");
if (fix && outPath != null)
{
    asm.Write(outPath);
    Console.WriteLine($"written: {outPath}");
}
