using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// IL-level patcher for FontOrg3.exe (see PATCH_NOTES.md in the repo for the rationale).
// usage: Patcher <FontOrg3.exe in> <Helper.dll> <FontOrg3.exe out>
static class Program
{
    static ModuleDefinition M;

    static int Main(string[] args)
    {
        string inPath = args[0], helperPath = args[1], outPath = args[2];
        var asm = AssemblyDefinition.ReadAssembly(inPath, new ReaderParameters { ReadWrite = false, InMemory = true });
        var helper = AssemblyDefinition.ReadAssembly(helperPath);
        M = asm.MainModule;

        var settings = M.GetType("FontOrg3.My.MySettings");
        var frmOptions = M.GetType("FontOrg3.frmOptions");
        var main = M.GetType("FontOrg3.Main");
        if (settings == null || frmOptions == null || main == null) throw new Exception("types not found");

        // ---------- 1. MySettings: add optRenamer (bool) and strRenamer (string) ----------
        var optRenamer = CloneSettingProperty(settings, "optLink", "optRenamer");
        var strRenamer = CloneSettingProperty(settings, "strLogFiles", "strRenamer");

        // ---------- 2. frmOptions ----------
        PatchOptionsForm(frmOptions, settings, optRenamer, strRenamer);

        // ---------- 3. Main: FontRenamer gating ----------
        PatchMain(main, settings, optRenamer, strRenamer, helper);

        if (M.AssemblyReferences.Any(r => r.Name == "System.Private.CoreLib")) throw new Exception("unexpected CoreLib reference");
        asm.Write(outPath);
        Console.WriteLine("written " + outPath);
        return 0;
    }

    // ----------------------------------------------------------------------------------
    static PropertyDefinition CloneSettingProperty(TypeDefinition settings, string template, string newName)
    {
        var src = settings.Properties.First(p => p.Name == template);
        var prop = new PropertyDefinition(newName, src.Attributes, src.PropertyType);
        foreach (var ca in src.CustomAttributes)
        {
            var nca = new CustomAttribute(ca.Constructor);
            foreach (var a in ca.ConstructorArguments) nca.ConstructorArguments.Add(a);
            prop.CustomAttributes.Add(nca);
        }
        prop.GetMethod = CloneSettingAccessor(settings, src.GetMethod, "get_" + newName, template, newName);
        prop.SetMethod = CloneSettingAccessor(settings, src.SetMethod, "set_" + newName, template, newName);
        settings.Properties.Add(prop);
        Console.WriteLine($"MySettings: added {src.PropertyType.Name} {newName}");
        return prop;
    }

    static MethodDefinition CloneSettingAccessor(TypeDefinition owner, MethodDefinition src, string name, string oldKey, string newKey)
    {
        var m = new MethodDefinition(name, src.Attributes, src.ReturnType);
        foreach (var p in src.Parameters) m.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, p.ParameterType));
        foreach (var ca in src.CustomAttributes) m.CustomAttributes.Add(new CustomAttribute(ca.Constructor));
        m.Body.InitLocals = src.Body.InitLocals;
        foreach (var v in src.Body.Variables) m.Body.Variables.Add(new VariableDefinition(v.VariableType));
        var il = m.Body.GetILProcessor();
        var map = new Dictionary<Instruction, Instruction>();
        foreach (var ins in src.Body.Instructions)
        {
            Instruction n;
            if (ins.OpCode == OpCodes.Ldstr && (string)ins.Operand == oldKey) n = il.Create(OpCodes.Ldstr, newKey);
            else n = CloneInstruction(il, ins);
            map[ins] = n;
            il.Append(n);
        }
        FixBranches(m.Body, map);
        if (src.Body.HasExceptionHandlers) throw new Exception("unexpected EH in setting accessor");
        owner.Methods.Add(m);
        return m;
    }

    static Instruction CloneInstruction(ILProcessor il, Instruction ins)
    {
        var n = il.Create(OpCodes.Nop);
        n.OpCode = ins.OpCode;
        n.Operand = ins.Operand;
        return n;
    }

    static void FixBranches(MethodBody body, Dictionary<Instruction, Instruction> map)
    {
        foreach (var ins in body.Instructions)
        {
            if (ins.Operand is Instruction t && map.ContainsKey(t)) ins.Operand = map[t];
            else if (ins.Operand is Instruction[] ts) ins.Operand = ts.Select(x => map.ContainsKey(x) ? map[x] : x).ToArray();
        }
    }

    // Insert `news` before `anchor`, redirecting every branch / handler that pointed at `anchor` to news[0].
    static void InsertBefore(MethodBody body, Instruction anchor, params Instruction[] news)
    {
        var il = body.GetILProcessor();
        var first = news[0];
        foreach (var ins in body.Instructions)
        {
            if (ins.Operand == anchor) ins.Operand = first;
            else if (ins.Operand is Instruction[] ts)
                for (int i = 0; i < ts.Length; i++) if (ts[i] == anchor) ts[i] = first;
        }
        foreach (var eh in body.ExceptionHandlers)
        {
            if (eh.TryStart == anchor) eh.TryStart = first;
            if (eh.TryEnd == anchor) eh.TryEnd = first;
            if (eh.HandlerStart == anchor) eh.HandlerStart = first;
            if (eh.HandlerEnd == anchor) eh.HandlerEnd = first;
            if (eh.FilterStart == anchor) eh.FilterStart = first;
        }
        foreach (var n in news) il.InsertBefore(anchor, n);
    }

    static MethodReference FindCallOperand(MethodDefinition m, Func<MethodReference, bool> pred)
    {
        foreach (var ins in m.Body.Instructions)
            if (ins.Operand is MethodReference mr && pred(mr)) return mr;
        throw new Exception("call operand not found in " + m.Name);
    }

    static MethodDefinition Method(TypeDefinition t, string name) => t.Methods.First(m => m.Name == name);
    static MethodReference Getter(TypeDefinition t, string prop) => t.Properties.First(p => p.Name == prop).GetMethod;

    // ----------------------------------------------------------------------------------
    static void PatchOptionsForm(TypeDefinition frm, TypeDefinition settings, PropertyDefinition optRenamer, PropertyDefinition strRenamer)
    {
        var init = Method(frm, "InitializeComponent");
        var load = Method(frm, "frmOptions_Load");
        var button1Click = Method(frm, "Button1_Click");
        var il = init.Body.GetILProcessor();

        // framework references, taken from existing IL so versions always match
        var setEnabled = FindCallOperand(init, mr => mr.Name == "set_Enabled" && mr.DeclaringType.Name == "Control");
        var getChecked = FindCallOperand(load, mr => mr.Name == "get_Checked" && mr.DeclaringType.Name == "CheckBox");
        var setChecked = FindCallOperand(init, mr => mr.Name == "set_Checked" && mr.DeclaringType.Name == "CheckBox");
        var setText = FindCallOperand(init, mr => mr.Name == "set_Text" && mr.DeclaringType.Name == "TextBox");
        var getDataBindings = FindCallOperand(init, mr => mr.Name == "get_DataBindings");
        var bindingCtor = FindCallOperand(init, mr => mr.Name == ".ctor" && mr.DeclaringType.Name == "Binding");
        var bindingsAdd = FindCallOperand(init, mr => mr.Name == "Add" && mr.DeclaringType.Name == "ControlBindingsCollection");
        var getDefault = FindCallOperand(init, mr => mr.Name == "get_Default" && mr.DeclaringType.Name == "MySettings");
        var setToolTip = FindCallOperand(init, mr => mr.Name == "SetToolTip");
        var getToolTip1 = Getter(frm, "ToolTip1");
        var resumeLayout = init.Body.Instructions.First(i => i.Operand is MethodReference mr && mr.Name == "ResumeLayout");
        // EventHandler ctor + CheckBox.add_CheckedChanged exist in the cbLogFiles property setter
        var cbLogFilesSetter = frm.Properties.First(p => p.Name == "cbLogFiles").SetMethod;
        var ehCtor = FindCallOperand(cbLogFilesSetter, mr => mr.Name == ".ctor" && mr.DeclaringType.Name == "EventHandler");
        var addCheckedChanged = FindCallOperand(cbLogFilesSetter, mr => mr.Name == "add_CheckedChanged");
        var eventHandlerType = ehCtor.DeclaringType;
        var eventArgsType = FindEventArgsType(cbLogFilesSetter.DeclaringType);

        var g_cbUse = Getter(frm, "cbUseAssumptions");
        var g_cbOverride = Getter(frm, "cbOverrideReality");
        var g_cbRenamer = Getter(frm, "cbRenamer");
        var g_tbRenamer = Getter(frm, "tbRenamer");
        var g_tbSound = Getter(frm, "tbSound");
        var g_Button1 = Getter(frm, "Button1");

        // --- 2a. remove the unconditional "Enabled = false" for cbOverrideReality and cbRenamer
        int removed = 0;
        var insts = init.Body.Instructions;
        for (int i = 1; i + 2 < insts.Count; i++)
        {
            if ((insts[i].OpCode == OpCodes.Call || insts[i].OpCode == OpCodes.Callvirt) && insts[i].Operand is MethodReference mr &&
                (mr.Name == "get_cbOverrideReality" || mr.Name == "get_cbRenamer") &&
                insts[i + 1].OpCode == OpCodes.Ldc_I4_0 &&
                insts[i + 2].Operand is MethodReference se && se.Name == "set_Enabled" &&
                insts[i - 1].OpCode == OpCodes.Ldarg_0)
            {
                foreach (var k in new[] { i - 1, i, i + 1, i + 2 }) { insts[k].OpCode = OpCodes.Nop; insts[k].Operand = null; }
                removed++;
            }
        }
        if (removed != 2) throw new Exception("expected to remove 2 Enabled=false statements, removed " + removed);
        Console.WriteLine("frmOptions.InitializeComponent: removed unconditional Enabled=false on cbOverrideReality and cbRenamer");

        // --- 2b. rename "... override reallity" label (typo in the original) and add a tooltip
        var lbl = insts.First(i => i.OpCode == OpCodes.Ldstr && ((string)i.Operand).Contains("override reallity"));
        lbl.Operand = "... ignore metadata";
        Console.WriteLine("frmOptions: relabelled override-reality checkbox");

        // --- 2c. new methods: UpdateDependentControls + two CheckedChanged handlers
        var voidT = M.TypeSystem.Void;
        var upd = new MethodDefinition("UpdateDependentControls", MethodAttributes.Private | MethodAttributes.HideBySig, voidT);
        {
            var p = upd.Body.GetILProcessor();
            void Set(MethodReference target, MethodReference source)
            {
                p.Emit(OpCodes.Ldarg_0); p.Emit(OpCodes.Call, target);
                p.Emit(OpCodes.Ldarg_0); p.Emit(OpCodes.Call, source);
                p.Emit(OpCodes.Callvirt, getChecked);
                p.Emit(OpCodes.Callvirt, setEnabled);
            }
            Set(g_cbOverride, g_cbUse);   // "... override reality" enabled only while "Use Assumption" is checked
            Set(g_tbRenamer, g_cbRenamer); // renamer path + Browse enabled only while "Use RedEar's Renamer" is checked
            Set(g_Button1, g_cbRenamer);
            p.Emit(OpCodes.Ret);
        }
        frm.Methods.Add(upd);

        MethodDefinition MakeHandler(string name)
        {
            var h = new MethodDefinition(name, MethodAttributes.Private | MethodAttributes.HideBySig, voidT);
            h.Parameters.Add(new ParameterDefinition("sender", ParameterAttributes.None, M.TypeSystem.Object));
            h.Parameters.Add(new ParameterDefinition("e", ParameterAttributes.None, eventArgsType));
            var p = h.Body.GetILProcessor();
            p.Emit(OpCodes.Ldarg_0); p.Emit(OpCodes.Call, upd); p.Emit(OpCodes.Ret);
            frm.Methods.Add(h);
            return h;
        }
        var hUse = MakeHandler("cbUseAssumptions_CheckedChanged");
        var hRen = MakeHandler("cbRenamer_CheckedChanged");

        // --- 2d. InitializeComponent additions (before ResumeLayout): bindings, initial values, tooltip, event wiring
        var add = new List<Instruction>();
        Instruction I(OpCode op) => il.Create(op);
        Instruction Io(OpCode op, object o) => o is MethodReference mr ? il.Create(op, mr) : o is string s ? il.Create(op, s) : o is MethodDefinition md ? il.Create(op, md) : throw new Exception();

        // cbRenamer.Checked = MySettings.Default.optRenamer
        add.AddRange(new[] { I(OpCodes.Ldarg_0), Io(OpCodes.Call, g_cbRenamer), Io(OpCodes.Call, getDefault), Io(OpCodes.Callvirt, optRenamer.GetMethod), Io(OpCodes.Callvirt, setChecked) });
        // cbRenamer.DataBindings.Add(new Binding("Checked", MySettings.Default, "optRenamer", true, OnPropertyChanged))
        add.AddRange(new[] { I(OpCodes.Ldarg_0), Io(OpCodes.Call, g_cbRenamer), Io(OpCodes.Callvirt, getDataBindings), Io(OpCodes.Ldstr, "Checked"), Io(OpCodes.Call, getDefault), Io(OpCodes.Ldstr, "optRenamer"), I(OpCodes.Ldc_I4_1), I(OpCodes.Ldc_I4_1), Io(OpCodes.Newobj, bindingCtor), Io(OpCodes.Callvirt, bindingsAdd) });
        // tbRenamer.Text = MySettings.Default.strRenamer
        add.AddRange(new[] { I(OpCodes.Ldarg_0), Io(OpCodes.Call, g_tbRenamer), Io(OpCodes.Call, getDefault), Io(OpCodes.Callvirt, strRenamer.GetMethod), Io(OpCodes.Callvirt, setText) });
        // tbRenamer.DataBindings.Add(new Binding("Text", MySettings.Default, "strRenamer", true, OnPropertyChanged))
        add.AddRange(new[] { I(OpCodes.Ldarg_0), Io(OpCodes.Call, g_tbRenamer), Io(OpCodes.Callvirt, getDataBindings), Io(OpCodes.Ldstr, "Text"), Io(OpCodes.Call, getDefault), Io(OpCodes.Ldstr, "strRenamer"), I(OpCodes.Ldc_I4_1), I(OpCodes.Ldc_I4_1), Io(OpCodes.Newobj, bindingCtor), Io(OpCodes.Callvirt, bindingsAdd) });
        // ToolTip1.SetToolTip(cbOverrideReality, "...")
        add.AddRange(new[] { I(OpCodes.Ldarg_0), Io(OpCodes.Call, getToolTip1), I(OpCodes.Ldarg_0), Io(OpCodes.Call, g_cbOverride),
            Io(OpCodes.Ldstr, "When a font matches an entry in Assumptions.txt, use ONLY the assumption's foundry/designer and ignore the font's own metadata"), Io(OpCodes.Callvirt, setToolTip) });
        // cbUseAssumptions.CheckedChanged += cbUseAssumptions_CheckedChanged ; cbRenamer.CheckedChanged += cbRenamer_CheckedChanged
        add.AddRange(new[] { I(OpCodes.Ldarg_0), Io(OpCodes.Call, g_cbUse), I(OpCodes.Ldarg_0), Io(OpCodes.Ldftn, hUse), Io(OpCodes.Newobj, ehCtor), Io(OpCodes.Callvirt, addCheckedChanged) });
        add.AddRange(new[] { I(OpCodes.Ldarg_0), Io(OpCodes.Call, g_cbRenamer), I(OpCodes.Ldarg_0), Io(OpCodes.Ldftn, hRen), Io(OpCodes.Newobj, ehCtor), Io(OpCodes.Callvirt, addCheckedChanged) });
        // ResumeLayout(false) is "ldarg.0; ldc.i4.0; callvirt ResumeLayout" -> insert before that ldarg.0
        var anchor = resumeLayout.Previous.Previous;
        if (anchor.OpCode != OpCodes.Ldarg_0) throw new Exception("unexpected IL before ResumeLayout");
        InsertBefore(init.Body, anchor, add.ToArray());
        Console.WriteLine("frmOptions.InitializeComponent: added renamer bindings, tooltip and CheckedChanged wiring");

        // --- 2e. frmOptions_Load: call UpdateDependentControls() before returning
        var ret = load.Body.Instructions.Last();
        if (ret.OpCode != OpCodes.Ret) throw new Exception("Load does not end in ret");
        var lil = load.Body.GetILProcessor();
        InsertBefore(load.Body, ret, lil.Create(OpCodes.Ldarg_0), lil.Create(OpCodes.Call, upd));
        Console.WriteLine("frmOptions_Load: calls UpdateDependentControls()");

        // --- 2f. Button1_Click (Browse for FontRenamer) wrote the chosen path into tbSound -> fix to tbRenamer,
        //         and start browsing in the application folder instead of c:\
        int fixedCalls = 0;
        foreach (var ins in button1Click.Body.Instructions)
        {
            if (ins.Operand is MethodReference mr && mr.Name == "get_tbSound") { ins.Operand = g_tbRenamer; fixedCalls++; }
        }
        if (fixedCalls != 1) throw new Exception("Button1_Click: expected exactly one tbSound access");
        var mainType = M.GetType("FontOrg3.Main");
        var getStartupPath = FindCallOperand(Method(mainType, "LoadAssumptions"), mr => mr.Name == "get_StartupPath");
        var cdrive = button1Click.Body.Instructions.First(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "c:\\");
        cdrive.OpCode = OpCodes.Call; cdrive.Operand = getStartupPath;
        Console.WriteLine("frmOptions.Button1_Click: Browse result now goes to tbRenamer (was tbSound)");
    }

    static TypeReference FindEventArgsType(TypeDefinition t)
    {
        foreach (var m in t.Methods)
            foreach (var p in m.Parameters)
                if (p.ParameterType.FullName == "System.EventArgs") return p.ParameterType;
        throw new Exception("EventArgs type ref not found");
    }

    // ----------------------------------------------------------------------------------
    static void PatchMain(TypeDefinition main, TypeDefinition settings, PropertyDefinition optRenamer, PropertyDefinition strRenamer, AssemblyDefinition helper)
    {
        var doProcess = Method(main, "doProcess");
        var src = helper.MainModule.GetType("RenamerHelper").Methods.First(m => m.Name == "RunFontRenamer");

        // 3a. copy helper method body into Main as a private static method
        var dst = new MethodDefinition("RunFontRenamer", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, M.ImportReference(src.ReturnType));
        foreach (var sp in src.Parameters) dst.Parameters.Add(new ParameterDefinition(sp.Name, sp.Attributes, M.ImportReference(sp.ParameterType)));
        dst.Body.InitLocals = true;
        dst.Body.MaxStackSize = src.Body.MaxStackSize;
        var varMap = new Dictionary<VariableDefinition, VariableDefinition>();
        foreach (var v in src.Body.Variables) { var nv = new VariableDefinition(M.ImportReference(v.VariableType)); varMap[v] = nv; dst.Body.Variables.Add(nv); }
        var il = dst.Body.GetILProcessor();
        var map = new Dictionary<Instruction, Instruction>();
        foreach (var ins in src.Body.Instructions)
        {
            var n = il.Create(OpCodes.Nop);
            n.OpCode = ins.OpCode;
            switch (ins.Operand)
            {
                case null: break;
                case MethodReference mr: n.Operand = M.ImportReference(mr); break;
                case FieldReference fr: n.Operand = M.ImportReference(fr); break;
                case TypeReference tr: n.Operand = M.ImportReference(tr); break;
                case VariableDefinition vd: n.Operand = varMap[vd]; break;
                case ParameterDefinition pd: n.Operand = dst.Parameters[pd.Index]; break;
                case Instruction _: case Instruction[] _: n.Operand = ins.Operand; break; // fixed below
                case CallSite _: throw new Exception("calli not supported");
                default: n.Operand = ins.Operand; break; // primitives / strings
            }
            map[ins] = n;
            il.Append(n);
        }
        FixBranches(dst.Body, map);
        foreach (var eh in src.Body.ExceptionHandlers)
        {
            var neh = new ExceptionHandler(eh.HandlerType)
            {
                TryStart = map[eh.TryStart], TryEnd = map[eh.TryEnd],
                HandlerStart = map[eh.HandlerStart], HandlerEnd = map[eh.HandlerEnd],
                CatchType = eh.CatchType == null ? null : M.ImportReference(eh.CatchType),
                FilterStart = eh.FilterStart == null ? null : map[eh.FilterStart]
            };
            dst.Body.ExceptionHandlers.Add(neh);
        }
        main.Methods.Add(dst);
        Console.WriteLine($"Main: added RunFontRenamer ({dst.Body.Instructions.Count} IL instructions, {dst.Body.ExceptionHandlers.Count} handlers)");

        // 3b. call it from doProcess, right before "Please be patient, gathering directory information"
        //     (i.e. before the hash tables / file list of the source folder are built)
        var insts = doProcess.Body.Instructions;
        var ldstr = insts.First(i => i.OpCode == OpCodes.Ldstr && ((string)i.Operand).StartsWith("Please be patient, gathering directory"));
        var anchor = ldstr.Previous.Previous; // ldarg.0 ; call get_tsStatus ; ldstr ; callvirt set_Text
        if (anchor.OpCode != OpCodes.Ldarg_0 || !(ldstr.Previous.Operand is MethodReference ts && ts.Name == "get_tsStatus")) throw new Exception("doProcess anchor mismatch");
        var getTsStatus = (MethodReference)ldstr.Previous.Operand;
        var getSettings = Getter(M.GetType("FontOrg3.My.MySettingsProperty"), "Settings");
        var getCboSource = Getter(main, "cboSource");
        var getText = FindCallOperand(doProcess, mr => mr.Name == "get_Text" && mr.DeclaringType.Name == "ComboBox");
        var intFOLog = main.Fields.First(f => f.Name == "intFOLog");
        var p = doProcess.Body.GetILProcessor();
        InsertBefore(doProcess.Body, anchor,
            p.Create(OpCodes.Call, getSettings), p.Create(OpCodes.Callvirt, optRenamer.GetMethod),
            p.Create(OpCodes.Call, getSettings), p.Create(OpCodes.Callvirt, strRenamer.GetMethod),
            p.Create(OpCodes.Ldarg_0), p.Create(OpCodes.Call, getCboSource), p.Create(OpCodes.Callvirt, getText),
            p.Create(OpCodes.Ldarg_0), p.Create(OpCodes.Call, getTsStatus),
            p.Create(OpCodes.Ldarg_0), p.Create(OpCodes.Ldfld, intFOLog),
            p.Create(OpCodes.Call, dst));
        Console.WriteLine("Main.doProcess: inserted RunFontRenamer(...) call before source-folder scan");
    }
}
