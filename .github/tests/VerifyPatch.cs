// VerifyPatch.cs — Reflection-based verification of the patched FontOrg3.exe
// Runs on Windows with .NET Framework 4.x (GitHub Actions windows-latest)
// Instantiates frmOptions, checks control states, simulates checkbox toggling,
// and verifies settings and the RunFontRenamer gate in Main.

using System;
using System.Collections.Generic;
using System.Configuration;
using System.Reflection;
using System.Windows.Forms;

// frmOptions_Load (original FontOrg code) calls VB's GetSetting(My.Application.Info.Title, ...),
// which reads HKCU\Software\VB and VBA Program Settings\<Title>. Info.Title comes from the
// ENTRY assembly, which under this harness is VerifyPatch.exe, so it must carry a title
// (FontOrg3.exe's own title is "FontOrg3").
[assembly: System.Reflection.AssemblyTitle("FontOrg3")]
[assembly: System.Reflection.AssemblyProduct("FontOrg3")]

class VerifyPatch
{
    static int passed = 0, failed = 0;
    static List<string> failures = new List<string>();

    static void Assert(bool condition, string testName)
    {
        if (condition)
        {
            passed++;
            Console.WriteLine(string.Format("  [PASS] {0}", testName));
        }
        else
        {
            failed++;
            failures.Add(testName);
            Console.WriteLine(string.Format("  [FAIL] {0}", testName));
        }
    }

    static object GetField(object obj, string name, BindingFlags flags)
    {
        var fi = obj.GetType().GetField(name, flags);
        if (fi != null) return fi.GetValue(obj);
        // Try property
        var pi = obj.GetType().GetProperty(name, flags);
        if (pi != null) return pi.GetValue(obj, null);
        return null;
    }

    static void InvokeMethod(object obj, string name, BindingFlags flags, params object[] args)
    {
        var mi = obj.GetType().GetMethod(name, flags);
        if (mi != null) mi.Invoke(obj, args);
        else Console.WriteLine(string.Format("  [WARN] Method '{0}' not found", name));
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            string exePath = args.Length > 0 ? args[0] : "FontOrg3.exe";
            Console.WriteLine(string.Format("Loading assembly: {0}", exePath));
            var asm = Assembly.LoadFrom(exePath);
            Console.WriteLine(string.Format("Assembly loaded: {0}", asm.FullName));

            var bf = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var bfStatic = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

            // ============================================================
            Console.WriteLine("\n=== Section 1: MySettings verification ===");
            // ============================================================
            var settingsType = asm.GetType("FontOrg3.My.MySettings");
            Assert(settingsType != null, "MySettings type exists");

            if (settingsType != null)
            {
                var defaultProp = settingsType.GetProperty("Default", bfStatic);
                Assert(defaultProp != null, "MySettings.Default property exists");

                // Check optOverrideReality setting
                var orProp = settingsType.GetProperty("optOverrideReality", bf);
                Assert(orProp != null, "optOverrideReality setting exists");
                if (orProp != null)
                {
                    var attrs = orProp.GetCustomAttributes(typeof(UserScopedSettingAttribute), false);
                    Assert(attrs.Length > 0, "optOverrideReality is UserScoped");
                    var defAttrs = orProp.GetCustomAttributes(typeof(DefaultSettingValueAttribute), false);
                    if (defAttrs.Length > 0)
                    {
                        var defVal = ((DefaultSettingValueAttribute)defAttrs[0]).Value;
                        Assert(defVal == "False", "optOverrideReality default is False");
                    }
                }

                // Check optRenamer setting
                var renProp = settingsType.GetProperty("optRenamer", bf);
                Assert(renProp != null, "optRenamer setting exists");
                if (renProp != null)
                {
                    var attrs = renProp.GetCustomAttributes(typeof(UserScopedSettingAttribute), false);
                    Assert(attrs.Length > 0, "optRenamer is UserScoped");
                    var defAttrs = renProp.GetCustomAttributes(typeof(DefaultSettingValueAttribute), false);
                    if (defAttrs.Length > 0)
                    {
                        var defVal = ((DefaultSettingValueAttribute)defAttrs[0]).Value;
                        Assert(defVal == "False", "optRenamer default is False");
                    }
                }

                // Check strRenamer setting
                var strProp = settingsType.GetProperty("strRenamer", bf);
                Assert(strProp != null, "strRenamer setting exists");
                if (strProp != null)
                {
                    var attrs = strProp.GetCustomAttributes(typeof(UserScopedSettingAttribute), false);
                    Assert(attrs.Length > 0, "strRenamer is UserScoped");
                    var defAttrs = strProp.GetCustomAttributes(typeof(DefaultSettingValueAttribute), false);
                    if (defAttrs.Length > 0)
                    {
                        var defVal = ((DefaultSettingValueAttribute)defAttrs[0]).Value;
                        Assert(defVal == "", "strRenamer default is empty string");
                    }
                }
            }

            // ============================================================
            Console.WriteLine("\n=== Section 2: frmOptions control verification ===");
            // ============================================================
            var formType = asm.GetType("FontOrg3.frmOptions");
            Assert(formType != null, "frmOptions type exists");

            if (formType != null)
            {
                // Instantiate the form (this runs InitializeComponent)
                Console.WriteLine("  Instantiating frmOptions...");
                var form = (Form)Activator.CreateInstance(formType);
                Console.WriteLine("  frmOptions instantiated successfully.");

                // Fire the Load event exactly as WinForms does when the dialog is shown.
                // frmOptions_Load is where FontOrg initialises every dependent control
                // (log path, sound path, duplicates combo, and now the patched ones),
                // so the state a user sees is the post-Load state.
                var onLoad = typeof(Form).GetMethod("OnLoad", bf, null, new Type[] { typeof(EventArgs) }, null);
                Assert(onLoad != null, "Form.OnLoad located via reflection");
                if (onLoad != null)
                {
                    onLoad.Invoke(form, new object[] { EventArgs.Empty });
                    Console.WriteLine("  frmOptions Load event fired.");
                }

                // --- Retrieve controls ---
                var cbUseAssumptions = (CheckBox)GetField(form, "_cbUseAssumptions", bf);
                var cbOverrideReality = (CheckBox)GetField(form, "_cbOverrideReality", bf);
                var cbRenamer = (CheckBox)GetField(form, "_cbRenamer", bf);
                var tbRenamer = (TextBox)GetField(form, "_tbRenamer", bf);

                Assert(cbUseAssumptions != null, "cbUseAssumptions control exists");
                Assert(cbOverrideReality != null, "cbOverrideReality control exists");
                Assert(cbRenamer != null, "cbRenamer control exists");
                Assert(tbRenamer != null, "tbRenamer control exists");

                // Find btnBrowseRenamer / Button1 — it's the Browse button for the renamer
                var btnBrowse = GetField(form, "_Button1", bf) as Button
                             ?? GetField(form, "_btnBrowseRenamer", bf) as Button;
                // Try the property name too
                if (btnBrowse == null)
                {
                    var pi = formType.GetProperty("Button1", bf);
                    if (pi != null) btnBrowse = pi.GetValue(form, null) as Button;
                }
                Assert(btnBrowse != null, "Browse button for renamer exists (Button1)");

                // --- Bug 1 tests: override reality ---
                if (cbUseAssumptions != null && cbOverrideReality != null)
                {
                    // Initial state: Use Assumption unchecked (default False)
                    // => override reality should be DISABLED
                    Assert(!cbUseAssumptions.Checked, "cbUseAssumptions starts unchecked (default)");
                    Assert(!cbOverrideReality.Enabled, "cbOverrideReality DISABLED when Use Assumption unchecked");

                    // Check "Use Assumption" => override reality should ENABLE
                    cbUseAssumptions.Checked = true;
                    Assert(cbOverrideReality.Enabled, "cbOverrideReality ENABLED when Use Assumption checked");

                    // Now check override reality itself
                    cbOverrideReality.Checked = true;
                    Assert(cbOverrideReality.Checked, "cbOverrideReality can be checked");

                    // Uncheck "Use Assumption" => override reality should disable again
                    cbUseAssumptions.Checked = false;
                    Assert(!cbOverrideReality.Enabled, "cbOverrideReality DISABLED again when Use Assumption unchecked");

                    // Check the label text
                    string orText = cbOverrideReality.Text;
                    Assert(orText.ToLower().Contains("ignore metadata"),
                        string.Format("cbOverrideReality label contains 'ignore metadata' (actual: '{0}')", orText));

                    // Check tooltip
                    var tooltipField = formType.GetField("_ToolTip1", bf);
                    if (tooltipField != null)
                    {
                        var tooltip = (ToolTip)tooltipField.GetValue(form);
                        string tip = tooltip.GetToolTip(cbOverrideReality);
                        Assert(!string.IsNullOrEmpty(tip), string.Format("cbOverrideReality has a tooltip: '{0}'", tip));
                    }

                    // Check data binding for optOverrideReality
                    bool hasORBinding = false;
                    foreach (Binding b in cbOverrideReality.DataBindings)
                    {
                        if (b.BindingMemberInfo.BindingMember == "optOverrideReality")
                            hasORBinding = true;
                    }
                    Assert(hasORBinding, "cbOverrideReality is data-bound to optOverrideReality");
                }

                // --- Bug 2 tests: renamer ---
                if (cbRenamer != null && tbRenamer != null)
                {
                    // cbRenamer should be ENABLED (user can interact with it)
                    Assert(cbRenamer.Enabled, "cbRenamer (Use RedEar's Renamer) is ENABLED / clickable");

                    // Initial state: renamer unchecked => path + browse disabled
                    Assert(!cbRenamer.Checked, "cbRenamer starts unchecked (default)");
                    Assert(!tbRenamer.Enabled, "tbRenamer DISABLED when renamer unchecked");
                    if (btnBrowse != null)
                        Assert(!btnBrowse.Enabled, "Browse button DISABLED when renamer unchecked");

                    // Check renamer => path + browse should enable
                    cbRenamer.Checked = true;
                    Assert(tbRenamer.Enabled, "tbRenamer ENABLED when renamer checked");
                    if (btnBrowse != null)
                        Assert(btnBrowse.Enabled, "Browse button ENABLED when renamer checked");

                    // Uncheck renamer => disable again
                    cbRenamer.Checked = false;
                    Assert(!tbRenamer.Enabled, "tbRenamer DISABLED again when renamer unchecked");
                    if (btnBrowse != null)
                        Assert(!btnBrowse.Enabled, "Browse button DISABLED again when renamer unchecked");

                    // Check data bindings
                    bool hasRenBinding = false;
                    foreach (Binding b in cbRenamer.DataBindings)
                    {
                        if (b.BindingMemberInfo.BindingMember == "optRenamer")
                            hasRenBinding = true;
                    }
                    Assert(hasRenBinding, "cbRenamer is data-bound to optRenamer");

                    bool hasStrBinding = false;
                    foreach (Binding b in tbRenamer.DataBindings)
                    {
                        if (b.BindingMemberInfo.BindingMember == "strRenamer")
                            hasStrBinding = true;
                    }
                    Assert(hasStrBinding, "tbRenamer is data-bound to strRenamer");
                }

                form.Dispose();
            }

            // ============================================================
            Console.WriteLine("\n=== Section 3: Main class — RunFontRenamer gate ===");
            // ============================================================
            var mainType = asm.GetType("FontOrg3.Main");
            Assert(mainType != null, "Main type (form) exists");

            if (mainType != null)
            {
                // Verify RunFontRenamer method exists with correct signature
                var rfr = mainType.GetMethod("RunFontRenamer", bfStatic);
                Assert(rfr != null, "RunFontRenamer static method exists in Main");

                if (rfr != null)
                {
                    var parms = rfr.GetParameters();
                    Assert(parms.Length >= 2, string.Format("RunFontRenamer has >= 2 params (actual: {0})", parms.Length));
                    if (parms.Length >= 2)
                    {
                        Assert(parms[0].ParameterType == typeof(bool),
                            "RunFontRenamer param[0] is bool (enabled flag)");
                        Assert(parms[1].ParameterType == typeof(string),
                            "RunFontRenamer param[1] is string (exePath)");
                    }
                }
            }

            // ============================================================
            Console.WriteLine("\n=== Section 4: Config file verification ===");
            // ============================================================
            // The .exe.config should be loadable alongside the assembly
            var config = ConfigurationManager.OpenExeConfiguration(exePath);
            if (config != null)
            {
                var userSettings = config.GetSectionGroup("userSettings");
                if (userSettings != null)
                {
                    var fontOrgSettings = userSettings.Sections["FontOrg3.My.MySettings"]
                                       as ClientSettingsSection;
                    if (fontOrgSettings != null)
                    {
                        bool foundOptRenamer = false, foundStrRenamer = false, foundOptOR = false;
                        foreach (SettingElement se in fontOrgSettings.Settings)
                        {
                            if (se.Name == "optRenamer") foundOptRenamer = true;
                            if (se.Name == "strRenamer") foundStrRenamer = true;
                            if (se.Name == "optOverrideReality") foundOptOR = true;
                        }
                        Assert(foundOptRenamer, "FontOrg3.exe.config contains optRenamer setting");
                        Assert(foundStrRenamer, "FontOrg3.exe.config contains strRenamer setting");
                        Assert(foundOptOR, "FontOrg3.exe.config contains optOverrideReality setting");
                    }
                    else
                    {
                        Assert(false, "FontOrg3.My.MySettings section found in config");
                    }
                }
                else
                {
                    Assert(false, "userSettings section group found in config");
                }
            }

            // ============================================================
            Console.WriteLine(string.Format("\n=== Results: {0} passed, {1} failed ===", passed, failed));
            // ============================================================
            if (failed > 0)
            {
                Console.WriteLine("\nFailed tests:");
                foreach (var f in failures)
                    Console.WriteLine(string.Format("  - {0}", f));
            }

            return failed > 0 ? 1 : 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(string.Format("FATAL: {0}", ex));
            return 2;
        }
    }
}
