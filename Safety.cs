using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

/// <summary>
/// Looks at what a mod could do, without running it. This finds the usual tricks of viruses, but no such
/// check can prove that a file is harmless.
/// </summary>
public static class Safety
{
    public class Finding
    {
        /// <summary>Continues the sentence "This mod can ...".</summary>
        public string Text;

        /// <summary>No normal mod for this game needs it. Such files are only installed if they are on the checked list.</summary>
        public bool Danger;
    }

    private const string Programs = "start other programs", Windows = "use Windows directly", Hidden = "load hidden code", Internet = "use the internet", Files = "change files",
        Registry = "change Windows settings", Pages = "open websites", Saves = "delete all saves";

    // The start of a full name, and what it means. The first match counts.
    private static readonly string[][] Meanings =
    {
        new[] { "System.Diagnostics.Process", Programs }, new[] { "System.Management.", Programs },
        new[] { "System.Reflection.Assembly::Load", Hidden }, new[] { "System.Reflection.Assembly::UnsafeLoad", Hidden }, new[] { "System.AppDomain::Load", Hidden },
        new[] { "System.AppDomain::ExecuteAssembly", Hidden }, new[] { "System.AppDomain::CreateInstance", Hidden }, new[] { "System.Reflection.Emit.AssemblyBuilder", Hidden },
        new[] { "System.CodeDom.", Hidden }, new[] { "Microsoft.CSharp.", Hidden }, new[] { "Mono.CSharp.", Hidden },
        new[] { "System.Runtime.InteropServices.Marshal::GetDelegateForFunctionPointer", Windows }, new[] { "MonoMod.Utils.DynDll", Windows },
        new[] { "Microsoft.Win32.", Registry },
        new[] { "System.Net.", Internet }, new[] { "UnityEngine.Networking.", Internet }, new[] { "UnityEngine.WWW", Internet },
        new[] { "UnityEngine.Application::OpenURL", Pages }, new[] { "UnityEngine.PlayerPrefs::DeleteAll", Saves },
        new[] { "System.IO.FileStream", Files }, new[] { "System.IO.StreamWriter", Files }, new[] { "System.IO.FileInfo", Files }, new[] { "System.IO.DirectoryInfo", Files },
        new[] { "System.IO.File::Write", Files }, new[] { "System.IO.File::Append", Files }, new[] { "System.IO.File::Delete", Files }, new[] { "System.IO.File::Move", Files },
        new[] { "System.IO.File::Copy", Files }, new[] { "System.IO.File::Create", Files }, new[] { "System.IO.File::Open", Files }, new[] { "System.IO.File::Replace", Files },
        new[] { "System.IO.Directory::Delete", Files }, new[] { "System.IO.Directory::Move", Files }, new[] { "System.IO.Directory::Create", Files }
    };

    // Names in texts, because code can also be reached by its name. Harmless mods have no reason to spell these.
    private static readonly string[][] Words =
    {
        new[] { "System.Diagnostics.Process", Programs }, new[] { "cmd.exe", Programs }, new[] { "powershell", Programs }, new[] { "/bin/sh", Programs }, new[] { "wscript", Programs },
        new[] { "System.Reflection.Assembly", Hidden }, new[] { "kernel32", Windows }, new[] { "ntdll", Windows }
    };

    private static readonly string[] Dangers = { Programs, Windows, Hidden, Registry };

    /// <summary>What this file could do, dangers first. Throws if it is no readable .NET file.</summary>
    public static List<Finding> Look(byte[] file)
    {
        var found = new HashSet<string>();
        using (var assembly = AssemblyDefinition.ReadAssembly(new MemoryStream(file)))
        {
            foreach (var module in assembly.Modules)
            {
                // Such files contain machine code, which this check can't read.
                if ((module.Attributes & ModuleAttributes.ILOnly) == 0) found.Add(Hidden);
                foreach (var resource in module.Resources.OfType<EmbeddedResource>())
                {
                    var data = resource.GetResourceData();
                    if (data.Length > 1 && data[0] == 'M' && data[1] == 'Z') found.Add(Hidden);
                }
                foreach (var member in module.GetMemberReferences()) Judge(member.DeclaringType.FullName + "::" + member.Name, found);
                foreach (var type in module.GetTypeReferences()) Judge(type.FullName, found);
                foreach (var method in module.GetTypes().SelectMany(t => t.Methods))
                {
                    if (method.IsPInvokeImpl) found.Add(Windows);
                    if (!method.HasBody) continue;
                    foreach (var text in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldstr).Select(i => (string)i.Operand))
                        foreach (var word in Words)
                            if (text.IndexOf(word[0], StringComparison.OrdinalIgnoreCase) >= 0) found.Add(word[1]);
                }
            }
        }
        return found.Select(t => new Finding { Text = t, Danger = Dangers.Contains(t) }).OrderBy(f => !f.Danger).ToList();
    }

    private static void Judge(string name, HashSet<string> found)
    {
        var meaning = Meanings.FirstOrDefault(m => name.StartsWith(m[0], StringComparison.Ordinal));
        if (meaning != null) found.Add(meaning[1]);
    }

    /// <summary>The fingerprint of a file. Two different files never share one.</summary>
    public static string Fingerprint(byte[] file)
    {
        return BitConverter.ToString(new SHA256Managed().ComputeHash(file)).Replace("-", "").ToLowerInvariant();
    }
}
