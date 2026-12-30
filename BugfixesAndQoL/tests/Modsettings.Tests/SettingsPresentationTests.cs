using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using System.Windows.Input;
using System.Xml;

internal static partial class Program
{
    private static object Get(object value, string property) => value.GetType().GetProperty(property, All).GetValue(value, null);
    private static bool Visible(object value, string property) => Get(value, property).ToString() == "Visible";
    private static void Execute(object value, string property) => ((ICommand)Get(value, property)).Execute(null);
    private static string SearchAttribute(XmlNode node, string name) => node.Attributes?.Cast<XmlAttribute>()
        .FirstOrDefault(a => a.LocalName == "ModSettingsSearch." + name)?.Value;
    private static string BindingProperty(string value) => Regex.Match(value ?? "", @"^\{Binding (\w+)").Groups[1].Value;

    private static string PrimaryEditorProperty(XmlNode editor)
    {
        string property = BindingProperty(editor.Attributes?[editor.LocalName == "CheckBox" ? "IsChecked" :
            editor.LocalName == "Slider" ? "Value" : "SelectedIndex"]?.Value);
        if (editor.LocalName != "Slider")
            return property;

        XmlNode text = editor.ParentNode.SelectSingleNode("./*[local-name()='TextBox']");
        string authoritative = text == null ? "" : BindingProperty(SearchAttribute(text, "StateValue"));
        return authoritative.Length > 0 && property == authoritative + "SliderValue" ? authoritative : property;
    }

    private static void SettingsPresentationTests(string workspace)
    {
        Type presentationType = mod.GetType("BugfixesAndQoL.ModSettingsPresentation", true);
        int cancelled = 0;
        object presentation = Activator.CreateInstance(presentationType, All, null,
            new object[] { (Action)(() => cancelled++) }, null);
        var topics = ((IEnumerable)Get(presentation, "Topics")).Cast<object>().ToArray();
        var options = ((IEnumerable)Get(presentation, "Options")).Cast<object>().ToArray();
        string file = Path.Combine(workspace, "BugfixesAndQoL/Override/ScriptExtenderUI/BugfixesAndQoLSettings.xaml");
        var document = new XmlDocument(); document.Load(file);
        XmlNode[] nodes = document.SelectNodes("//*").Cast<XmlNode>().ToArray();
        XmlNode[] topicNodes = nodes.Where(n => SearchAttribute(n, "IsSection") == "True").ToArray();
        Check(topicNodes.Length == topics.Length &&
            new HashSet<string>(topicNodes.Select(n => SearchAttribute(n, "SectionKey")))
                .SetEquals(topics.Select(t => (string)Get(t, "Key"))) &&
            topicNodes.All(n => !Ancestors(n.ParentNode).Any(a => SearchAttribute(a, "IsSection") == "True")),
            "each topic has one heading and topics are not nested");
        Check(topicNodes.All(n => n.Attributes?["Width"]?.Value.Contains("ViewportWidth, ElementName=SettingsViewport") == true &&
            n.Attributes?["HorizontalAlignment"]?.Value == "Left"), "topics have a finite viewport width even with horizontal Auto scrolling");
        Type widthConverter = mod.GetType("BugfixesAndQoL.SettingsTopicWidthConverter", true);
        object converter = Activator.CreateInstance(widthConverter);
        MethodInfo convert = widthConverter.GetMethod("Convert");
        Type scrollViewer = presentationType.GetProperty("BulkActionsVisibility").PropertyType.Assembly.GetType("Noesis.ScrollViewer", true);
        Type widthType = scrollViewer.Assembly.GetType("Noesis.FrameworkElement", true).GetProperty("Width").PropertyType;
        Func<object, float> topicWidth = v =>
        {
            object result = convert.Invoke(converter, new object[] { v, widthType, null, System.Globalization.CultureInfo.InvariantCulture });
            // Noesis checks assignability before accepting converter output; numeric
            // equality alone missed the boxed Double regression on its Single Width.
            Check(widthType.IsInstanceOfType(result) && result is float,
                "converter output matches the installed Noesis Width type for every input");
            float width = (float)result;
            Check(!float.IsNaN(width) && !float.IsInfinity(width) && width >= 0,
                "converted width is finite and nonnegative");
            return width;
        };
        Check(topicWidth(500.0) == 480f && topicWidth(320.0f) == 300f &&
            topicWidth(40f) == 20f && topicWidth(20f) == 0f && topicWidth(10f) == 0f,
            "viewport binding reserves the actual page margins even in narrow views");
        foreach (object input in new object[] { null, 0.0, 0f, -1.0, -1f,
            double.NaN, double.PositiveInfinity, double.NegativeInfinity,
            float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            Check(topicWidth(input) == 0f, "initial or invalid viewport sizes use zero width");
        Check(topicWidth(double.MaxValue) == float.MaxValue, "large finite input cannot overflow the Noesis Width type");
        Check(scrollViewer.GetProperty("ViewportWidth") != null, "the installed Noesis assembly exposes the bound viewport member");
        Type buttonType = scrollViewer.Assembly.GetType("Noesis.Button", true);
        Check(new[] { "Template", "ContentTemplate", "Foreground", "IsMouseOver", "IsKeyboardFocused" }
            .All(name => buttonType.GetProperty(name) != null), "plain header uses supported installed Noesis properties");
        Check(topics.All(t => !Visible(t, "ContentVisibility") && Visible(t, "Visibility")), "first visit shows every closed topic");
        Check(topics.All(t => !(bool)Get(t, "IsExpanded")), "initial vector-arrow state is closed");
        XmlNode headingStyle = nodes.Single(n => n.LocalName == "Style" && n.Attributes.Cast<XmlAttribute>().Any(a => a.LocalName == "Key" && a.Value == "TopicHeading"));
        Check(headingStyle.SelectSingleNode(".//*[local-name()='ControlTemplate']/*[local-name()='Border' and @Background='Transparent' and @BorderThickness='0']/*[local-name()='ContentPresenter']") != null,
            "topic headings replace the default colored button chrome with transparent content");
        foreach (string trigger in new[] { "IsMouseOver", "IsKeyboardFocused" })
            Check(headingStyle.SelectSingleNode(".//*[local-name()='Trigger' and @Property='" + trigger + "']/*[local-name()='Setter' and @Property='Foreground']") != null,
                "plain headings retain visible feedback: " + trigger);
        XmlNode chevronStyle = nodes.Single(n => n.LocalName == "Style" && n.Attributes.Cast<XmlAttribute>().Any(a => a.LocalName == "Key" && a.Value == "TopicChevron"));
        string closedPath = chevronStyle.SelectSingleNode("./*[local-name()='Setter' and @Property='Data']").Attributes["Value"].Value;
        string openPath = chevronStyle.SelectSingleNode(".//*[local-name()='DataTrigger' and @Binding='{Binding IsExpanded}']/*[local-name()='Setter' and @Property='Data']").Attributes["Value"].Value;
        Check(closedPath != openPath && closedPath.EndsWith("Z") && openPath.EndsWith("Z"), "open and closed arrows use distinct filled vector paths");
        foreach (XmlNode topicNode in topicNodes)
        {
            XmlNode head = topicNode.SelectSingleNode("./*[local-name()='Button']");
            Check(head.Attributes?["Style"]?.Value == "{StaticResource TopicHeading}" &&
                head.SelectSingleNode(".//*[local-name()='Path' and @Style='{StaticResource TopicChevron}']") != null &&
                !head.OuterXml.Contains(".Arrow}"), "every topic uses the plain header and a font-independent arrow");
            XmlNode count = head.SelectSingleNode(".//*[local-name()='Run' and contains(@Text,'.CountText}')]");
            Check(count?.Attributes?["Foreground"]?.Value == "#FFBBBBBB" && count.Attributes?["FontSize"]?.Value == "14",
                "option count is visually secondary");
            XmlNode[] inline = count?.ParentNode.ChildNodes.Cast<XmlNode>().Where(n => n.NodeType == XmlNodeType.Element).ToArray();
            Check(inline?.Length == 3 && inline[0].Attributes?["Text"]?.Value.EndsWith(".Title}") == true &&
                inline[1].Attributes?["Text"]?.Value == " " && ReferenceEquals(inline[2], count) &&
                count.ParentNode.Attributes?["TextWrapping"]?.Value == "Wrap",
                "topic title and count share one wrapping text with a single space");
        }
        foreach (string role in new[] { "Client", "Host" })
        {
            XmlNode title = nodes.Single(n => n.LocalName == "TextBlock" && n.Attributes?["Text"]?.Value == "{Binding " + role + "OptionsText}");
            XmlNode roleRow = title.ParentNode;
            XmlNode[] actions = roleRow.SelectNodes(".//*[local-name()='Button']").Cast<XmlNode>().ToArray();
            Check(roleRow.LocalName == "WrapPanel" && actions.Length == 2 &&
                actions.All(n => n.Attributes?["Margin"]?.Value == "4,0,0,0") &&
                roleRow.SelectSingleNode(".//*[local-name()='ColumnDefinition']") == null,
                "role title and bulk commands flow together without a stretching gap: " + role);
        }

        // Read the actual editor bindings, rather than fixing the total to a historical snapshot.
        var editors = nodes.Where(n => n.LocalName == "CheckBox" || n.LocalName == "Slider" || n.LocalName == "ComboBox")
            .Where(n => Ancestors(n).Any(a => SearchAttribute(a, "SectionKey")?.StartsWith("bugfixes.topic.", StringComparison.Ordinal) == true))
            .Select(n => new { Node = n, Property = PrimaryEditorProperty(n) })
            .Where(x => x.Property.Length > 0).ToArray();
        Check(editors.Length == options.Length && editors.Select(e => e.Property).Distinct().Count() == editors.Length,
            "each current main editor appears exactly once");
        Check(new HashSet<string>(editors.Select(e => e.Property)).SetEquals(options.Select(o => (string)Get(o, "PropertyName"))),
            "all current options have presentation metadata, without stale entries");
        // These XAML guardrails target the reported spacing regression. Actual wrap
        // positions still require acceptance in the game's native Noesis renderer.
        foreach (var editor in editors.Where(e => e.Node.LocalName == "Slider" || e.Node.LocalName == "ComboBox"))
        {
            XmlNode group = editor.Node.ParentNode;
            XmlNode flow = group.ParentNode;
            // Host-only controls share a DockPanel with the collapsed Trail rule selector.
            if (flow.LocalName == "DockPanel" && group.Attributes?["apiui:TrailRule.Input"]?.Value ==
                "BugfixesAndQoL_Serp|" + editor.Property)
            {
                var selector = flow.SelectSingleNode("./*[local-name()='ComboBox']");
                Check(selector?.Attributes?["Visibility"]?.Value == "Collapsed" &&
                    selector.Attributes?["apiui:TrailRule.Key"]?.Value == "BugfixesAndQoL_Serp|" + editor.Property,
                    "paired Trail rule selector: " + editor.Property);
                flow = flow.ParentNode;
            }
            XmlNode row = Ancestors(editor.Node).First(a => SearchAttribute(a, "Key") != null);
            XmlNode label = flow.SelectSingleNode("./*[local-name()='TextBlock']");
            Check(group.LocalName == "WrapPanel" && flow.LocalName == "WrapPanel" &&
                group.Attributes?["Margin"]?.Value == "4,0,0,0" &&
                label?.Attributes?["Text"]?.Value == SearchAttribute(row, "Title") &&
                label.Attributes?["TextWrapping"]?.Value == "Wrap" && label.Attributes?["Margin"] == null &&
                flow.SelectSingleNode(".//*[local-name()='ColumnDefinition']") == null &&
                editor.Node.Attributes?["Grid.Column"] == null,
                "value editor follows its wrapping title without a stretching column: " + editor.Property);
            string width = editor.Node.LocalName == "Slider" || editor.Property == "SpriteSheetMergeModeIndex" ? "160" : "180";
            Check(editor.Node.Attributes?["Width"]?.Value == width,
                "compact editor preserves its usable width: " + editor.Property);
        }
        Check(topics.Sum(t => (int)Get(t, "OptionCount")) == editors.Length, "topic counts count main editors only");
        foreach (var editor in editors)
        {
            object option = options.Single(o => (string)Get(o, "PropertyName") == editor.Property);
            XmlNode row = Ancestors(editor.Node).First(a => SearchAttribute(a, "Key") != null);
            Check(SearchAttribute(row, "Key") == (string)Get(option, "Key"), "stable unique search key: " + editor.Property);
            XmlNode topicNode = Ancestors(row).First(a => SearchAttribute(a, "IsSection") == "True");
            object topic = topics.Single(t => (string)Get(t, "Key") == SearchAttribute(topicNode, "SectionKey"));
            string authority = (bool)Get(topic, "IsHost") ? "CanEditHostSettings" : "CanEditClientSettings";
            string editorAuthority = authority;
            if (modelType.GetProperty(editor.Property).GetCustomAttributesData().Any(attribute =>
                attribute.AttributeType.Name == "MissionIndependentAttribute"))
            {
                Check(authority == "CanEditHostSettings", "mission-independent option retains host ownership");
                editorAuthority = "CanEditMissionIndependentHostSettings";
                Check(!Ancestors(editor.Node).Any(node => node.Attributes?["IsEnabled"]?.Value == "{Binding CanEditHostSettings}"),
                    "mission-independent editor remains outside mission-locked containers");
            }
            if (editor.Property == "EnableAutoSend")
            {
                // AutoSend adds a mission lock to the ordinary personal permission.
                // Prove the actual stronger gate instead of accepting arbitrary bindings.
                Check(authority == "CanEditClientSettings", "AutoSend remains a personal option");
                editorAuthority = "CanConfigureAutoSend";
                MethodInfo gate = modelType.GetProperty(editorAuthority).GetGetMethod();
                MethodInfo personalPermission = modelType.GetProperty(authority).GetGetMethod();
                // ResolveMethod returns a declaring-type view; inherited GetProperty
                // may return a different reflected-type view of the same definition.
                Check(Instructions(gate).Any(instruction => instruction.Item2 is MethodBase called &&
                    called.Module == personalPermission.Module && called.MetadataToken == personalPermission.MetadataToken),
                    "AutoSend gate retains the shared personal permission");
                object model = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(modelType);
                FieldInfo missionLock = modelType.GetField("autoSendMissionLocked", All);
                missionLock.SetValue(model, false);
                Check(Equals(gate.Invoke(model, null), personalPermission.Invoke(model, null)),
                    "unlocked AutoSend gate preserves the shared personal permission");
                missionLock.SetValue(model, true);
                Check(!(bool)gate.Invoke(model, null), "active-mission AutoSend gate rejects editing");
            }
            Check(Ancestors(editor.Node).Any(a => a.Attributes?["IsEnabled"]?.Value == "{Binding " + editorAuthority + "}"),
                "editor retains role authority: " + editor.Property);
            Check(!Ancestors(topicNode).Any(a => a.Attributes?["IsEnabled"] != null), "topic header remains browsable independently of authority");
            XmlNode marker = row.ChildNodes.Cast<XmlNode>().Single(n => n.LocalName == "ContentControl");
            Check(marker.Attributes?["DataContext"]?.Value == "{Binding SettingsPresentation." + editor.Property + "}" &&
                marker.Attributes?["Content"]?.Value == "{Binding Symbol}" &&
                marker.Attributes?["Style"]?.Value == "{StaticResource RecommendationMarker}" &&
                marker.SelectSingleNode("./*[local-name()='ContentControl.ToolTip']/*[local-name()='ToolTip']/@Content")?.Value == "{Binding ToolTip}" &&
                marker.Attributes?["ToolTipService.ShowDuration"]?.Value == "60000" &&
                SearchAttribute(marker, "Exclude") == "True" &&
                marker.Attributes?["Grid.Column"] == null &&
                row.SelectSingleNode("*[local-name()='Grid.ColumnDefinitions']/*[1]")?.Attributes?["Width"]?.Value == "28",
                "fixed left recommendation column: " + editor.Property);
            // The classification itself is editorial metadata in ModSettingsPresentation.Recommendations.cs;
            // every shown option must carry one and its marker must match it.
            string symbol = (string)Get(option, "Symbol");
            Check((symbol == "★" && !(bool)Get(option, "IsPreference")) || (symbol == "" && (bool)Get(option, "IsPreference")),
                "every option has an explicit classification with a matching marker: " + editor.Property);
            Check((string)Get(option, "ReasonKey") == "BugfixesAndQoL.SettingsRework.Reason." + editor.Property,
                "reason is keyed to the stable setting identity: " + editor.Property);
        }
        NewFixSettingsTests(modelType);
        // Guard the reported false checkbox affordance and font-dependent icon regression.
        // Native Noesis rendering/scaling still needs visual acceptance in the game.
        XmlNode markerStyle = nodes.Single(n => n.LocalName == "Style" && n.Attributes.Cast<XmlAttribute>()
            .Any(a => a.LocalName == "Key" && a.Value == "RecommendationMarker"));
        Check(markerStyle.Attributes?["TargetType"]?.Value == "{x:Type ContentControl}" &&
            new[] { "Focusable", "IsTabStop" }.All(property => markerStyle.SelectSingleNode(
                "./*[local-name()='Setter' and @Property='" + property + "' and @Value='False']") != null),
            "recommendation marker cannot take keyboard focus");
        XmlNode personTemplate = nodes.Single(n => n.LocalName == "ControlTemplate" && n.Attributes.Cast<XmlAttribute>()
            .Any(a => a.LocalName == "Key" && a.Value == "PreferencePersonTemplate"));
        XmlNode personPath = personTemplate.SelectSingleNode("./*[local-name()='Path']");
        Check(personPath?.Attributes?["Data"]?.Value == "{StaticResource PreferencePersonGeometry}" &&
            personPath.Attributes?["Fill"]?.Value == "#FFCCCCCC" &&
            personPath.Attributes?["Width"]?.Value == "16" && personPath.Attributes?["Height"]?.Value == "16" &&
            personPath.Attributes?["Stroke"] == null && personTemplate.ChildNodes.Cast<XmlNode>().Count(n => n.NodeType == XmlNodeType.Element) == 1,
            "personal preference is an unframed filled vector icon");
        XmlNode geometry = nodes.Single(n => n.LocalName == "PathGeometry" && n.Attributes.Cast<XmlAttribute>()
            .Any(a => a.LocalName == "Key" && a.Value == "PreferencePersonGeometry"));
        Type geometryType = scrollViewer.Assembly.GetType("Noesis.PathGeometry", true);
        Type contentControlType = scrollViewer.Assembly.GetType("Noesis.ContentControl", true);
        Check(geometryType.GetProperty("Figures") != null && !string.IsNullOrWhiteSpace(geometry.Attributes?["Figures"]?.Value) &&
            new[] { "Content", "Template", "Focusable", "IsTabStop" }.All(property => contentControlType.GetProperty(property) != null),
            "person marker uses properties exposed by the installed Noesis assembly");
        Check(markerStyle.SelectSingleNode(".//*[local-name()='DataTrigger' and @Binding='{Binding IsPreference}' and @Value='True']/*[local-name()='Setter' and @Property='Template' and @Value='{StaticResource PreferencePersonTemplate}']") != null,
            "preference classification selects the vector template");
        XmlNode legendLabel = nodes.Single(n => n.LocalName == "TextBlock" &&
            n.Attributes?["Text"]?.Value == "{Binding SettingsPresentation.LegendPreferenceText}");
        Check(legendLabel.ParentNode.SelectSingleNode("./*[local-name()='ContentControl' and @Template='{StaticResource PreferencePersonTemplate}' and @Focusable='False' and @IsTabStop='False']") != null,
            "legend and option markers share the same noninteractive person template");
        object keepRange = options.Single(o => (string)Get(o, "PropertyName") == "RemoveAIKeepRangeLimit");
        var keepEditor = editors.Single(e => e.Property == "RemoveAIKeepRangeLimit");
        XmlNode keepRow = Ancestors(keepEditor.Node).First(a => SearchAttribute(a, "Key") != null);
        Check(Get(keepRange, "Category").ToString() == "Fixes" &&
            (string)Get(keepRange, "Symbol") == "★" && !(bool)Get(keepRange, "IsPreference") &&
            keepRow.ParentNode.Attributes?["Visibility"]?.Value == "{Binding SettingsPresentation.HostAi.FixesVisibility}" &&
            keepRow.ParentNode.ChildNodes.Cast<XmlNode>().Last(n => n.LocalName == "Grid") == keepRow &&
            SearchAttribute(keepRow, "Key") == "bugfixes.remove-ai-keep-range-limit" &&
            keepEditor.Node.Attributes?["IsChecked"]?.Value == "{Binding RemoveAIKeepRangeLimit, Mode=TwoWay}",
            "AI keep range is recommended and appears once at the end of AI fixes with its original binding and search identity");
        const string marketOption = "EnableAiMarketOverbuyFix";
        object marketFix = options.Single(o => (string)Get(o, "PropertyName") == marketOption);
        var marketEditor = editors.Single(e => e.Property == marketOption);
        XmlNode marketRow = Ancestors(marketEditor.Node).First(a => SearchAttribute(a, "Key") != null);
        Check(Get(marketFix, "Category").ToString() == "Fixes" && (string)Get(marketFix, "Symbol") == "★" &&
            marketRow.ParentNode.Attributes?["Visibility"]?.Value == "{Binding SettingsPresentation.HostAi.FixesVisibility}" &&
            SearchAttribute(marketRow, "Key") == "bugfixes.enable-ai-market-overbuy-fix",
            "AI overbuy correction is discoverable as a recommended AI fix");
        const string raidTunnelersOption = "EnableAiRaidTunnelers";
        object raidTunnelersFix = options.Single(o => (string)Get(o, "PropertyName") == raidTunnelersOption);
        var raidTunnelersEditor = editors.Single(e => e.Property == raidTunnelersOption);
        XmlNode raidTunnelersRow = Ancestors(raidTunnelersEditor.Node).First(a => SearchAttribute(a, "Key") != null);
        Check(Get(raidTunnelersFix, "Category").ToString() == "Fixes" && (string)Get(raidTunnelersFix, "Symbol") == "★" &&
            raidTunnelersRow.ParentNode.Attributes?["Visibility"]?.Value == "{Binding SettingsPresentation.HostAi.FixesVisibility}" &&
            SearchAttribute(raidTunnelersRow, "Key") == "bugfixes.enable-ai-raid-tunnelers" &&
            raidTunnelersEditor.Node.SelectSingleNode("ancestor::*[@IsEnabled='{Binding CanEditHostSettings}']") != null,
            "AI raid tunnelers are a recommended host AI fix with a unique search identity");
        PropertyInfo raidTunnelersProperty = modelType.GetProperty(raidTunnelersOption);
        Check(raidTunnelersProperty.GetCustomAttributesData().Any(a => a.AttributeType.Name == "SyncHostOnlyAttribute"),
            "AI raid tunnelers are host synchronized");
        var raidTunnelersReset = Instructions(modelType.GetMethod("ResetToDefault", All));
        Check(raidTunnelersReset.Select((instruction, index) => new { instruction, index }).Any(item =>
            Equals(item.instruction.Item2, raidTunnelersProperty.GetSetMethod()) && item.index > 0 &&
            raidTunnelersReset[item.index - 1].Item1 == OpCodes.Ldc_I4_1),
            "compiled reset enables AI raid tunnelers through the synchronized setter");
        foreach (var entry in new[] {
            new { Option = "EnableAiOutpostRetargetFix", Key = "bugfixes.enable-ai-outpost-retarget-fix" },
            new { Option = "EnableAiOutpostDefenseTargetFix", Key = "bugfixes.enable-ai-outpost-defense-target-fix" } })
        {
            string outpostOption = entry.Option;
            object outpostFix = options.Single(o => (string)Get(o, "PropertyName") == outpostOption);
            var outpostEditor = editors.Single(e => e.Property == outpostOption);
            XmlNode outpostRow = Ancestors(outpostEditor.Node).First(a => SearchAttribute(a, "Key") != null);
            Check(Get(outpostFix, "Category").ToString() == "Fixes" && (string)Get(outpostFix, "Symbol") == "★" &&
                outpostRow.ParentNode.Attributes?["Visibility"]?.Value == "{Binding SettingsPresentation.HostAi.FixesVisibility}" &&
                SearchAttribute(outpostRow, "Key") == entry.Key,
                "Outpost option is discoverable as a recommended AI fix");
            var outpostReset = Instructions(modelType.GetMethod("ResetToDefault", All));
            Check(outpostReset.Select((instruction, index) => new { instruction, index }).Any(item =>
                item.instruction.Item2 is MethodBase method && method.Name == "set_" + outpostOption &&
                item.index > 0 && outpostReset[item.index - 1].Item1 == OpCodes.Ldc_I4_1),
                "compiled reset enables the Outpost fix through its synchronized setter");
        }
        object lordFix = options.Single(o => (string)Get(o, "PropertyName") == "EnableLordReturnTeleportFix");
        var lordEditor = editors.Single(e => e.Property == "EnableLordReturnTeleportFix");
        XmlNode lordRow = Ancestors(lordEditor.Node).First(a => SearchAttribute(a, "Key") != null);
        Check(Get(lordFix,"Category").ToString() == "Fixes" && (string)Get(lordFix,"Symbol") == "★" &&
            lordRow.ParentNode.Attributes?["Visibility"]?.Value == "{Binding SettingsPresentation.HostTroops.FixesVisibility}" &&
            SearchAttribute(lordRow,"Key") == "bugfixes.lord-return-teleport-fix" &&
            lordEditor.Node.SelectSingleNode("ancestor::*[@IsEnabled='{Binding CanEditHostSettings}']") != null,
            "Lord teleport is a recommended host troop fix with a unique search identity");
        var troopRows = lordRow.ParentNode.ChildNodes.Cast<XmlNode>().Where(n => n.LocalName == "Grid").ToArray();
        int lordOrdinal = Array.IndexOf(troopRows, lordRow);
        Check(lordOrdinal > 0 && SearchAttribute(troopRows[lordOrdinal-1],"Key") == "bugfixes.enable-healer-attack-command-fix",
            "Lord option directly follows the healer correction");
        object treeDecay = options.Single(o => (string)Get(o, "PropertyName") == "EnableTreeBlightDecayFix");
        var treeEditor = editors.Single(e => e.Property == "EnableTreeBlightDecayFix");
        XmlNode treeRow = Ancestors(treeEditor.Node).First(a => SearchAttribute(a, "Key") != null);
        Check(Get(treeDecay, "Category").ToString() == "Fixes" && (string)Get(treeDecay, "Symbol") == "★" &&
            !(bool)Get(treeDecay, "IsPreference") &&
            treeRow.ParentNode.Attributes?["Visibility"]?.Value == "{Binding SettingsPresentation.HostEconomy.FixesVisibility}",
            "tree decay is Recommended in Host Economy Fixes");
        object moatTerrain = options.Single(o => (string)Get(o, "PropertyName") == "EnableMoatTerrainRestoration");
        var moatEditor = editors.Single(e => e.Property == "EnableMoatTerrainRestoration");
        Check(Get(moatTerrain, "Category").ToString() == "Fixes" && (bool)Get(moatTerrain, "IsPreference") &&
            (string)Get(moatTerrain, "Symbol") == "" &&
            moatEditor.Node.SelectSingleNode("ancestor::*[@IsEnabled='{Binding CanEditHostSettings}']") != null,
            "moat terrain is a host-controlled fix classified as a personal preference");
        Check(modelType.GetProperty("EnableMoatTerrainRestoration").GetCustomAttributesData()
            .Any(a => a.AttributeType.Name == "SyncHostOnlyAttribute"), "moat terrain is synchronized by the host");
        XmlNode humanCrenels = editors.Single(e => e.Property == "EnableCrenelCheckerboard").Node;
        XmlNode aiCrenels = editors.Single(e => e.Property == "EnableCrenelCheckerboardAI").Node;
        XmlNode humanRow = Ancestors(humanCrenels).First(n => SearchAttribute(n, "Key") != null);
        XmlNode aiRow = Ancestors(aiCrenels).First(n => SearchAttribute(n, "Key") != null);
        Check(humanRow.ParentNode == aiRow.ParentNode && humanRow.ParentNode.LocalName == "WrapPanel" &&
            SearchAttribute(humanRow, "Title") != SearchAttribute(aiRow, "Title") &&
            humanCrenels.Attributes["Content"].Value != aiCrenels.Attributes["Content"].Value,
            "crenel owner checkboxes share a row with distinct labels and search titles");
        object diagonalFix = options.Single(o => (string)Get(o, "PropertyName") == "FixDiagonalCrenelHeights");
        var diagonalEditor = editors.Single(e => e.Property == "FixDiagonalCrenelHeights");
        XmlNode diagonalRow = Ancestors(diagonalEditor.Node).First(n => SearchAttribute(n, "Key") != null);
        var diagonalProperty = modelType.GetProperty("FixDiagonalCrenelHeights");
        var diagonalReset = Instructions(modelType.GetMethod("ResetToDefault", All));
        XmlNode afterDiagonal = diagonalRow.NextSibling;
        while (afterDiagonal != null && afterDiagonal.NodeType != XmlNodeType.Element) afterDiagonal = afterDiagonal.NextSibling;
        Check(Get(diagonalFix, "Category").ToString() == "Fixes" && (string)Get(diagonalFix, "Symbol") == "★" &&
            !(bool)Get(diagonalFix, "IsPreference") &&
            SearchAttribute(diagonalRow, "Key") == "bugfixes.diagonal-crenel-heights" &&
            diagonalRow.ParentNode == humanRow.ParentNode.ParentNode && afterDiagonal == humanRow.ParentNode &&
            diagonalRow.ParentNode.Attributes?["Visibility"]?.Value == "{Binding SettingsPresentation.HostSiege.FixesVisibility}" &&
            diagonalEditor.Node.Attributes?["IsEnabled"] == null &&
            diagonalEditor.Node.SelectSingleNode("ancestor::*[@IsEnabled='{Binding CanEditHostSettings}']") != null &&
            diagonalProperty.GetCustomAttributesData().Any(a => a.AttributeType.Name == "SyncHostOnlyAttribute") &&
            diagonalReset.Select((instruction, index) => new { instruction, index }).Any(item =>
                item.instruction.Item2 is MethodBase method && method.Name == "set_FixDiagonalCrenelHeights" &&
                item.index > 0 && diagonalReset[item.index - 1].Item1 == OpCodes.Ldc_I4_1),
            "diagonal crenel fix is a recommended, host-synchronized siege fix directly before the checkerboard options, independent of its owner groups, reset to on");
        foreach (var editor in editors.Where(e => e.Property.StartsWith("AlignExistingCrenels", StringComparison.Ordinal)))
        {
            string required = editor.Property == "AlignExistingCrenelsInEditor"
                ? "EnableCrenelCheckerboardAI" : "HasCrenelCheckerboardOwners";
            Check(BindingProperty(editor.Node.Attributes["IsEnabled"]?.Value) == required,
                "crenel align editor availability agrees with its applicable owner groups: " + editor.Property);
        }
        object pitchFix = options.Single(o => (string)Get(o, "PropertyName") == "EnablePitchStairsFix");
        var pitchEditor = editors.Single(e => e.Property == "EnablePitchStairsFix");
        XmlNode pitchRow = Ancestors(pitchEditor.Node).First(a => SearchAttribute(a, "Key") != null);
        Check(Get(pitchFix, "Category").ToString() == "Fixes" && (string)Get(pitchFix, "Symbol") == "★" &&
            !(bool)Get(pitchFix, "IsPreference") &&
            pitchRow.ParentNode.Attributes?["Visibility"]?.Value == "{Binding SettingsPresentation.HostSiege.FixesVisibility}" &&
            SearchAttribute(pitchRow, "Key") == "bugfixes.pitch-stairs-fix" &&
            pitchEditor.Node.Attributes?["IsEnabled"]?.Value == "{Binding CanConfigurePitchStairs}" &&
            pitchEditor.Node.SelectSingleNode("ancestor::*[@IsEnabled='{Binding CanEditHostSettings}']") != null,
            "pitch stairs is a recommended host siege fix with mission-aware editing");
        var siegeRows = pitchRow.ParentNode.ChildNodes.Cast<XmlNode>().Where(n => n.LocalName == "Grid").ToArray();
        int pitchOrdinal = Array.IndexOf(siegeRows, pitchRow);
        var wallDepositEditor = editors.Single(e => e.Property == "EnableWallDepositRestoration");
        XmlNode wallDepositRow = Ancestors(wallDepositEditor.Node).First(a => SearchAttribute(a, "Key") != null);
        int wallDepositOrdinal = Array.IndexOf(siegeRows, wallDepositRow);
        Check(wallDepositOrdinal > 0 && SearchAttribute(siegeRows[wallDepositOrdinal - 1], "Key") == "bugfixes.moat-terrain-restoration" &&
            pitchOrdinal == wallDepositOrdinal + 1 &&
            wallDepositEditor.Node.SelectSingleNode("ancestor::*[@IsEnabled='{Binding CanEditHostSettings}']") != null &&
            modelType.GetProperty("EnableWallDepositRestoration").GetCustomAttributesData().Any(a => a.AttributeType.Name == "SyncHostOnlyAttribute"),
            "wall deposits is host-controlled and appears immediately after moat terrain restoration");
        var pitchProperty = modelType.GetProperty("EnablePitchStairsFix");
        Check(pitchProperty.GetCustomAttributesData().Any(a => a.AttributeType.Name == "SyncHostOnlyAttribute") &&
            Instructions(pitchProperty.SetMethod).Any(i => i.Item2 is MethodBase method && method.Name == "SetSetting"),
            "compiled pitch property retains host sync and the central setter");
        var pitchReset = Instructions(modelType.GetMethod("ResetToDefault", All));
        Check(pitchReset.Select((instruction, index) => new { instruction, index }).Any(item =>
            item.instruction.Item2 is MethodBase method && method.Name == "set_EnablePitchStairsFix" &&
            item.index > 0 && pitchReset[item.index - 1].Item1 == OpCodes.Ldc_I4_1),
            "compiled reset assigns true through the actual pitch setter and its mission guard");
        Type terrainType = mod.GetType("BugfixesAndQoL.MoatTerrain.TerrainRuntime", true);
        object terrainRuntime = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(terrainType);
        object saveRegistration = terrainType.GetMethod("CreateSaveRegistration", All).Invoke(terrainRuntime, null);
        Check((bool)Get(saveRegistration, "SimulationRelevant") && Get(saveRegistration, "Scope").ToString() == "SaveGamesAndMaps" &&
            (string)Get(saveRegistration, "SaveDataIdentifier") == "BugfixesAndQoL.MoatTerrain" &&
            (int)Get(saveRegistration, "CurrentVersion") == 1 && (int)Get(saveRegistration, "MinimumReaderVersion") == 1,
            "production moat record participates in multiplayer comparison and map/save persistence with schema 1");
        Check(options.All(o => o.GetType().GetProperties().All(p => p.GetCustomAttributesData().All(a =>
            !a.AttributeType.Name.StartsWith("Sync") && a.AttributeType.Name != "PresetLocalAttribute"))), "view metadata is not a setting");
        Check(modelType.GetProperty("SettingsPresentation").SetMethod == null &&
            modelType.GetProperty("SettingsPresentation").GetCustomAttributesData().Count == 0, "presentation is read-only unclassified view state");

        object example = options.First();
        object originalKind = Get(example, "Recommendation");
        string originalReason = (string)Get(example, "ReasonKey");
        Type kind = mod.GetType("BugfixesAndQoL.SettingsRecommendationKind", true);
        MethodInfo approve = example.GetType().GetMethod("SetApprovedRecommendation", All);
        approve.Invoke(example, new[] { Enum.Parse(kind, "Recommended"), "Confirmed example reason" });
        Check((string)Get(example, "Symbol") == "★" && !(bool)Get(example, "IsPreference"), "approved recommendation uses gold-star state");
        approve.Invoke(example, new[] { Enum.Parse(kind, "Preference"), "Confirmed preference reason" });
        Check((string)Get(example, "Symbol") == "" && (bool)Get(example, "IsPreference"), "approved preference selects a vector icon without a text glyph");
        approve.Invoke(example, new object[] { Enum.Parse(kind, "Unreviewed"), null });
        Check((string)Get(example, "Symbol") == "" && !(bool)Get(example, "IsPreference"), "removing editorial classification clears both star and person icon");
        bool rejectedReason = false;
        try { approve.Invoke(example, new object[] { Enum.Parse(kind, "Recommended"), "" }); }
        catch (TargetInvocationException ex) { rejectedReason = ex.InnerException is ArgumentException; }
        Check(rejectedReason, "visible recommendations require an explanatory reason");
        approve.Invoke(example, new[] { originalKind, originalReason });
        MethodInfo format = example.GetType().GetMethod("FormatToolTip", All);
        Func<string, string> firstLanguage = key => "first/" + key;
        Func<string, string> nextLanguage = key => "next/" + key;
        string firstTooltip = (string)format.Invoke(example, new object[] { firstLanguage });
        string nextTooltip = (string)format.Invoke(example, new object[] { nextLanguage });
        Check(firstTooltip.Contains("first/" + originalReason) && nextTooltip.Contains("next/" + originalReason) && firstTooltip != nextTooltip,
            "tooltip resolves its locale key on demand instead of caching a language at startup");
        var tooltipChanges = new List<string>();
        ((INotifyPropertyChanged)example).PropertyChanged += (_, args) => tooltipChanges.Add(args.PropertyName);
        presentationType.GetMethod("RefreshLocalization", All).Invoke(presentation, null);
        Check(tooltipChanges.SequenceEqual(new[] { "ToolTip" }), "catalog language refresh updates marker tooltip bindings");

        object display = Get(presentation, "ClientDisplay"), controls = Get(presentation, "ClientControls");
        object hostControls = Get(presentation, "HostControls");
        Check(Equals(Get(hostControls, "Title"), Get(controls, "Title")) && (bool)Get(hostControls, "IsHost"),
            "occupied-wall demolition shares the controls theme title and keeps its host section");
        var autoSend = Get(presentation, "EnableAutoSend");
        XmlNode autoSendRow = nodes.Single(node => SearchAttribute(node, "Key") == (string)Get(autoSend, "Key"));
        Check(SearchAttribute(autoSendRow.ParentNode, "SectionKey") == (string)Get(controls, "Key") &&
            Get(autoSend, "Category").ToString() == "Qol" && !(bool)Get(controls, "IsHost"),
            "AutoSend appears in personal client controls QoL");
        var areaConstruction = Get(presentation, "EnableAreaConstruction");
        XmlNode constructionRow = nodes.Single(n => SearchAttribute(n, "Key") == (string)Get(areaConstruction, "Key"));
        Check(SearchAttribute(constructionRow.PreviousSibling, "Key") == "bugfixes.area-demolition" &&
            SearchAttribute(constructionRow.ParentNode, "SectionKey") == (string)Get(controls, "Key") &&
            Get(areaConstruction, "Category").ToString() == "Qol",
            "area construction appears immediately after area demolition in client controls QoL");
        foreach (string name in new[] { "EmptyStockpileLimit", "EmptyGranaryArmouryLimit" })
        {
            var limit = Get(presentation, name);
            XmlNode limitRow = nodes.Single(n => SearchAttribute(n, "Key") == (string)Get(limit, "Key"));
            Check(SearchAttribute(limitRow.ParentNode, "SectionKey") == (string)Get(hostControls, "Key") &&
                Get(limit, "Category").ToString() == "Qol", name + " appears in host controls QoL");
        }
        int notifications = 0;
        var headingChanges = new HashSet<string>();
        ((INotifyPropertyChanged)display).PropertyChanged += (_, e) => { notifications++; headingChanges.Add(e.PropertyName); };
        Execute(display, "ToggleCommand"); Execute(controls, "ToggleCommand");
        Check(Visible(display, "ContentVisibility") && Visible(controls, "ContentVisibility"), "several topics open together");
        Check((bool)Get(display, "IsExpanded") && (bool)Get(controls, "IsExpanded"), "manual expansion updates vector arrows");
        Execute(presentation, "ExpandHostCommand");
        Check(topics.Where(t => (bool)Get(t, "IsHost")).All(t => Visible(t, "ContentVisibility")), "host expand all");
        Execute(presentation, "CollapseHostCommand");
        Check(topics.Where(t => (bool)Get(t, "IsHost")).All(t => !Visible(t, "ContentVisibility")) && Visible(display, "ContentVisibility"),
            "bulk operation is limited to its role");
        Check(notifications > 0, "view changes publish binding notifications");
        Check(new[] { "FixesSearchTitle", "QolSearchTitle", "PossibleSearchTitle" }.All(headingChanges.Contains),
            "topic refresh notifies the category search bindings along with its localized title");

        // Use the real shared catalog on the production XAML. Test doubles supply only text/item getters.
        // No native UI is created, measured, traversed or required by this fixture.
        object fixture = CreateSearchFixture(nodes, topics);
        Type catalog = modelType.BaseType.Assembly.GetType("APIShared.ModSettings.ModSettingsSearchCatalog", true);
        MethodInfo register = catalog.GetMethod("RegisterSource", BindingFlags.Public | BindingFlags.Static);
        register.Invoke(null, new object[] { fixture, file, null, "BFQoL search fixture", null });
        object[] read = { fixture, null };
        Check((bool)catalog.GetMethod("TryGetEntries").Invoke(null, read), "shared source registered");
        object entries = read[1];
        object[] indexed = ((IEnumerable)entries).Cast<object>().ToArray();
        Check(options.All(o => indexed.Any(e => (string)Get(e, "Key") == (string)Get(o, "Key"))), "closed-topic XAML catalog includes every main option");
        Check(indexed.Count(e => (bool)Get(e, "IsSection")) == topics.Length,
            "category metadata does not add global section hits that suppress individual options");
        Type matcher = catalog.Assembly.GetType("APIShared.ModSettings.ModSettingsSearchMatcher", true);
        MethodInfo match = matcher.GetMethods().Single(m => m.Name == "IsMatch" && m.GetParameters().Length == 8);
        Func<object, string, bool, bool> matches = (entry, query, tips) => (bool)match.Invoke(null, new object[]
        {
            query, tips, "", Get(entry, "Key"), Get(entry, "Title"), Get(entry, "ToolTip"), Get(entry, "SectionKey"), Get(entry, "SectionTitle")
        });
        foreach (object option in options)
        {
            string key = (string)Get(option, "Key"), category = Get(option, "Category").ToString();
            var editor = editors.Single(e => e.Property == (string)Get(option, "PropertyName"));
            XmlNode topicNode = Ancestors(editor.Node).First(a => SearchAttribute(a, "IsSection") == "True");
            string topicKey = SearchAttribute(topicNode, "SectionKey");
            string topicName = Regex.Match(SearchAttribute(topicNode, "SectionTitle"), @"SettingsPresentation\.(\w+)\.Title").Groups[1].Value;
            object entry = indexed.Single(e => (string)Get(e, "Key") == key);
            object label = Get(SearchFixtureBase.Labels, topicName);
            Check((string)Get(entry, "SectionKey") == topicKey &&
                (string)Get(entry, "SectionTitle") == (string)Get(label, category + "SearchTitle"),
                "every option retains its theme and receives exactly its category: " + key);
            string query = category == "Qol" ? "QoL" : category == "Possible" ? "Fixes?" : "Fixes";
            Check(matches(entry, query, false), "category matches without tooltip search: " + key);
            Check(matches(entry, Get(label, "Title") + " " + query, false),
                "theme and category can be combined: " + key);
            Check(matches(entry, query + " " + Get(entry, "Title"), false),
                "category and option title can be combined: " + key);
            if (category == "Possible") Check(matches(entry, "Fixes", false), "Fixes includes Fixes?: " + key);
        }
        MethodInfo refresh = presentationType.GetMethod("RefreshSearch", All);
        Action<string, bool, string> search = (text, tooltips, exact) => refresh.Invoke(presentation, new[] { (object)text, tooltips, exact, entries, Enum.ToObject(catalog.Assembly.GetType("APIShared.ModSettings.ModSettingsSearchStateFilter", true), 0), fixture });

        object performance = Get(presentation, "HostTroops"), market = Get(presentation, "ClientMarket");
        string performanceKey = (string)Get(performance, "Key");
        object assassin = Get(presentation, "EnableLordUnitControls");
        string assassinKey = (string)Get(assassin, "Key");
        foreach (string query in new[] { "QoL", "qol", "Fixes", "Fixes?" })
        {
            search(query, false, "");
            foreach (object topic in topics)
            {
                object[] found = indexed.Where(e => !(bool)Get(e, "IsSection") &&
                    (string)Get(e, "SectionKey") == (string)Get(topic, "Key") && matches(e, query, false)).ToArray();
                Check(Visible(topic, "Visibility") == (found.Length > 0), "local and global category matches agree: " + query + "/" + Get(topic, "Key"));
                foreach (string category in new[] { "Fixes", "Qol", "Possible" })
                    Check(Visible(topic, category + "Visibility") == found.Any(e =>
                        (options.FirstOrDefault(o => (string)Get(o, "Key") == (string)Get(e, "Key")) is object option
                            ? Get(option, "Category").ToString() : "Qol") == category),
                        "only matching category headings remain: " + query + "/" + Get(topic, "Key") + "/" + category);
            }
        }
        Check(indexed.Any(e => (string)Get(e, "Key") == "bugfixes.market-good.fixture" && matches(e, "QoL", false)),
            "dynamic market goods inherit the QoL category");
        Check(indexed.Any(e => (string)Get(e, "Key") == "bugfixes.restore-hd-market-order" && matches(e, "QoL", false)),
            "auxiliary market actions inherit the QoL category");
        search("QoL Theme HostTroops", false, "");
        Check(Visible(performance, "ContentVisibility") && Visible(performance, "QolVisibility") &&
            !Visible(performance, "FixesVisibility") && !Visible(display, "Visibility"),
            "combined theme/category query opens only the matching category");
        search("", false, assassinKey);
        Check(Visible(performance, "ContentVisibility") && !Visible(display, "Visibility") && !Visible(presentation, "BulkActionsVisibility"),
            "exact global option opens closed topic and hides unrelated topics");
        Check((bool)Get(performance, "IsExpanded"), "search expansion updates the vector arrow");
        Check(!Visible(performance, "FixesVisibility") && Visible(performance, "QolVisibility"), "only matching category heading remains");
        Execute(presentation, "ExpandHostCommand"); Execute(performance, "ToggleCommand");
        search("", false, "");
        Check(!Visible(performance, "ContentVisibility") && Visible(display, "ContentVisibility") && Visible(controls, "ContentVisibility"),
            "search and commands during search do not overwrite manual expansion");
        Check(!(bool)Get(performance, "IsExpanded"), "clearing search restores the arrow's manual state");
        search("", false, performanceKey);
        Check(Visible(performance, "FixesVisibility") && Visible(performance, "QolVisibility"), "exact theme hit reveals its categories");
        search("Theme HostTroops", false, "");
        Check(Visible(performance, "ContentVisibility"), "theme title text reveals its options");
        search("Help.EnableLordUnitControlsHelpText", false, "");
        Check(!Visible(performance, "Visibility"), "tooltip search can be disabled");
        search("Help.EnableLordUnitControlsHelpText", true, "");
        Check(Visible(performance, "ContentVisibility"), "tooltip search reveals matching closed topic");
        search("", false, "bugfixes.market-good.fixture");
        Check(Visible(market, "ContentVisibility") && Visible(market, "QolVisibility"), "dynamic goods exact hit reveals editor and QoL heading");
        search("", false, "bugfixes.restore-hd-market-order");
        Check(Visible(market, "ContentVisibility"), "restore action reveals its editor");
        search("no-such-setting-xyz", true, "");
        Check(topics.All(t => !Visible(t, "Visibility")), "no match leaves no empty topics");
        search("", true, "");
        Check(topics.All(t => Visible(t, "Visibility")) && Visible(display, "ContentVisibility") && !Visible(market, "ContentVisibility"),
            "clearing filter restores the session view");
        Execute(presentation, "CollapseClientCommand");
        Check(cancelled > 0, "closing/hiding hotkey topic cancels capture");

        // A replacement catalog changes metadata without changing the remembered manual state.
        register.Invoke(null, new object[] { fixture, file, null, "BFQoL refreshed fixture", null });
        read = new object[] { fixture, null }; catalog.GetMethod("TryGetEntries").Invoke(null, read); entries = read[1];
        search("", true, assassinKey);
        Check(Visible(performance, "ContentVisibility"), "refreshed catalog remains searchable");
        search("", true, "");
        Check(!Visible(performance, "ContentVisibility"), "catalog replacement preserves manual state");
        try
        {
            SearchTopicLabel.QolTitle = "Komfort";
            register.Invoke(null, new object[] { fixture, file, null, "BFQoL localized fixture", null });
            read = new object[] { fixture, null }; catalog.GetMethod("TryGetEntries").Invoke(null, read); entries = read[1];
            search("Komfort Theme HostTroops", false, "");
            Check(Visible(performance, "QolVisibility") && !Visible(performance, "FixesVisibility"),
                "re-registering localized metadata refreshes category text");
            Check(!((IEnumerable)entries).Cast<object>().Any(e => matches(e, "QoL", false)),
                "old category text is absent after a language refresh");
        }
        finally
        {
            SearchTopicLabel.QolTitle = "QoL";
            register.Invoke(null, new object[] { fixture, file, null, "BFQoL restored fixture", null });
            read = new object[] { fixture, null }; catalog.GetMethod("TryGetEntries").Invoke(null, read); entries = read[1];
            search("", false, "");
        }
        bool[] manualTopicVisibility = topics.Select(topic => Visible(topic, "ContentVisibility")).ToArray();
        Type stateType = catalog.Assembly.GetType("APIShared.ModSettings.ModSettingsSearchStateFilter", true);
        refresh.Invoke(presentation, new object[] { "", false, "", entries, Enum.ToObject(stateType, 1), fixture });
        Check(topics.All(t => !Visible(t, "Visibility")), "unsupported values and unchecked checkboxes do not create active topics");
        ((SearchFixtureBase)fixture).EnableLordUnitControls = true;
        refresh.Invoke(presentation, new object[] { "", false, "", entries, Enum.ToObject(stateType, 1), fixture });
        Check(Visible(performance, "ContentVisibility") && !Visible(display, "Visibility"), "status-only search opens the matching topic");
        refresh.Invoke(presentation, new object[] { "QoL", false, "", entries, Enum.ToObject(stateType, 1), fixture });
        Check(Visible(performance, "QolVisibility") && !Visible(performance, "FixesVisibility") && !Visible(display, "Visibility"),
            "category and active-state filters combine");
        ((SearchFixtureBase)fixture).EnableLordUnitControls = false;
        refresh.Invoke(presentation, new object[] { "", false, "", entries, Enum.ToObject(stateType, 2), fixture });
        Check(Visible(performance, "ContentVisibility"), "inactive checkbox opens its topic");
        search("", false, "");
        Check(topics.Select(topic => Visible(topic, "ContentVisibility")).SequenceEqual(manualTopicVisibility), "clearing status restores the manual session view");

        Check(topicNodes.All(n => !n.SelectNodes(".//*[local-name()='ScrollViewer']").Cast<XmlNode>().Any()), "no nested scrolling in topics");
        Check(nodes.Where(n => n.LocalName == "Button" && Ancestors(n).Any(a => SearchAttribute(a, "IsSection") == "True"))
            .All(n => n.Attributes?["ToolTipService.ShowDuration"]?.Value == "60000" &&
                n.SelectSingleNode("./*[local-name()='Button.ToolTip']/*[local-name()='ToolTip']/@Content") != null), "new and retained buttons have 60s tooltips");
        string[] expectedKeys = null;
        foreach (string locale in Directory.GetFiles(Path.Combine(workspace, "BugfixesAndQoL/Locales"), "*.txt"))
        {
            string[] lines = File.ReadAllLines(locale);
            string[] keys = lines.Where(l => l.StartsWith("BugfixesAndQoL.SettingsRework.", StringComparison.Ordinal)).Select(l => l.Split('=')[0]).ToArray();
            Check(keys.Length == keys.Distinct().Count() && keys.All(k => lines.Any(l => l.StartsWith(k + "=") && l.Length > k.Length + 1)), "nonempty unique locale additions: " + Path.GetFileName(locale));
            Check(options.All(o => keys.Contains((string)Get(o, "ReasonKey"))), "every approved reason exists: " + Path.GetFileName(locale));
            Check(!lines.Where(l => l.StartsWith("BugfixesAndQoL.SettingsRework.Reason.")).Any(l => Regex.IsMatch(l.Split('=')[1], @"\b\w+HelpText\b")),
                "reason texts contain readable descriptions rather than getter placeholders: " + Path.GetFileName(locale));
            Check(lines.Any(l => l.StartsWith("BugfixesAndQoL.SettingsRework.Reason.InaccessibleAIBuildingDemolitionProtection=") && l.Contains("(1)")),
                "recommended demolition-protection slider value is explicit: " + Path.GetFileName(locale));
            if (expectedKeys == null) expectedKeys = keys;
            Check(new HashSet<string>(expectedKeys).SetEquals(keys), "rework locale parity: " + Path.GetFileName(locale));
        }
    }

    private static void NewFixSettingsTests(Type modelType)
    {
        string[] localOptions =
        {
            "EnableRuinTerrainSideFix", "EnableAttackHereModeFix", "EnableCustomLordNervousSpeechFix",
            "KeepFixesSuppressMessagesLocal"
        };
        string[] hostOptions =
        {
            "EnableEditorRegionRefresh", "EnableMultiplayerAutosaveDeferral", "EnableAiSelectionRepair"
        };
        const string startupOption = "EnableStartupUiReadinessGuard";
        var defaults = Instructions(modelType.GetConstructors(All).Single());
        var reset = Instructions(modelType.GetMethod("ResetToDefault", All));
        foreach (string name in localOptions.Concat(hostOptions).Concat(new[] { startupOption }))
        {
            PropertyInfo property = modelType.GetProperty(name);
            var scopes = property.GetCustomAttributesData()
                .Select(attribute => attribute.AttributeType.Name)
                .Where(attribute => attribute == "PresetLocalAttribute" ||
                    attribute == "SyncHostOnlyAttribute" || attribute == "SyncPerPlayerAttribute")
                .ToArray();
            string[] expectedScope = name == startupOption ? Array.Empty<string>() :
                new[] { hostOptions.Contains(name) ? "SyncHostOnlyAttribute" : "PresetLocalAttribute" };
            Check(scopes.SequenceEqual(expectedScope), "correct authority and persistence scope: " + name);

            if (name != startupOption)
            {
                var backingField = modelType.GetField(char.ToLowerInvariant(name[0]) + name.Substring(1), All);
                Check(defaults.Skip(1).Select((instruction, index) => new { instruction, index }).Any(item =>
                    item.instruction.Item1 == OpCodes.Stfld && Equals(item.instruction.Item2, backingField) &&
                    defaults[item.index].Item1 == OpCodes.Ldc_I4_1), "missing old-preset values default to enabled: " + name);
            }
            Check(reset.Skip(1).Select((instruction, index) => new { instruction, index }).Any(item =>
                Equals(item.instruction.Item2, property.GetSetMethod()) &&
                reset[item.index].Item1 == OpCodes.Ldc_I4_1), "reset re-enables fix: " + name);
        }

        PropertyInfo startup = modelType.GetProperty(startupOption);
        Type plugin = mod.GetType("BugfixesAndQoL.BugfixesAndQoLPlugin", true);
        var awake = Instructions(plugin.GetMethod("Awake", All));
        int configKey = awake.FindIndex(instruction => instruction.Item1 == OpCodes.Ldstr &&
            Equals(instruction.Item2, startupOption));
        Check(configKey > 0 && awake[configKey - 1].Item1 == OpCodes.Ldstr &&
            Equals(awake[configKey - 1].Item2, "Startup") && awake[configKey + 1].Item1 == OpCodes.Ldc_I4_1,
            "startup protection defaults to enabled in the early BepInEx configuration");
        Check(Instructions(startup.GetGetMethod()).Any(instruction =>
            instruction.Item2 is MethodBase method && method.DeclaringType.Name == "ConfigEntry`1" &&
            method.Name == "get_Value") &&
            Instructions(startup.GetSetMethod()).Any(instruction =>
            instruction.Item2 is MethodBase method && method.DeclaringType.Name == "ConfigEntry`1" &&
            method.Name == "set_Value"), "startup checkbox uses the early BepInEx value directly");
    }

    private static object CreateSearchFixture(XmlNode[] nodes, object[] topics)
    {
        SearchFixtureBase.Labels = new SearchPresentationLabels();
        var assembly = AppDomain.CurrentDomain.DefineDynamicAssembly(new AssemblyName("BFQoLSettingsSearchFixture"), AssemblyBuilderAccess.Run);
        TypeBuilder type = assembly.DefineDynamicModule("Fixture").DefineType("SearchFixture", TypeAttributes.Public, typeof(SearchFixtureBase));
        string[] properties = nodes.SelectMany(n => n.Attributes?.Cast<XmlAttribute>() ?? Enumerable.Empty<XmlAttribute>())
            .Select(a => BindingProperty(a.Value)).Where(p => p.EndsWith("Text", StringComparison.Ordinal)).Distinct().ToArray();
        foreach (string property in properties)
        {
            PropertyBuilder p = type.DefineProperty(property, PropertyAttributes.None, typeof(string), Type.EmptyTypes);
            MethodBuilder getter = type.DefineMethod("get_" + property, MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig, typeof(string), Type.EmptyTypes);
            ILGenerator il = getter.GetILGenerator(); il.Emit(OpCodes.Ldstr, "Help." + property); il.Emit(OpCodes.Ret); p.SetGetMethod(getter);
        }
        return Activator.CreateInstance(type.CreateType());
    }
}

public class SearchFixtureBase
{
    public bool EnableLordUnitControls { get; set; }
    public static SearchPresentationLabels Labels;
    public SearchPresentationLabels SettingsPresentation => Labels;
    public SearchGoodFixture[] MarketGoodsOrderItems => new[] { new SearchGoodFixture() };
}
public class SearchGoodFixture
{
    public string SearchKey => "bugfixes.market-good.fixture";
    public string SearchTitle => "Fixture goods";
    public string GoodToolTip => "Fixture goods tooltip";
}
public class SearchTopicLabel
{
    public static string QolTitle = "QoL";
    public string Title { get; set; }
    public string FixesSearchTitle => Title + " Fixes";
    public string QolSearchTitle => Title + " " + QolTitle;
    public string PossibleSearchTitle => Title + " Fixes?";
}
public class SearchPresentationLabels
{
    public SearchTopicLabel ClientDisplay => new SearchTopicLabel { Title = "Theme ClientDisplay" };
    public SearchTopicLabel ClientControls => new SearchTopicLabel { Title = "Theme ClientControls" };
    public SearchTopicLabel ClientMenus => new SearchTopicLabel { Title = "Theme ClientMenus" };
    public SearchTopicLabel ClientMarket => new SearchTopicLabel { Title = "Theme ClientMarket" };
    public SearchTopicLabel HostSetup => new SearchTopicLabel { Title = "Theme HostSetup" };
    public SearchTopicLabel HostAi => new SearchTopicLabel { Title = "Theme HostAi" };
    public SearchTopicLabel HostAivFixes => new SearchTopicLabel { Title = "Theme HostAivFixes" };
    public SearchTopicLabel HostTroops => new SearchTopicLabel { Title = "Theme HostTroops" };
    public SearchTopicLabel HostEconomy => new SearchTopicLabel { Title = "Theme HostEconomy" };
    public SearchTopicLabel HostControls => ClientControls;
    public SearchTopicLabel HostSiege => new SearchTopicLabel { Title = "Theme HostSiege" };
    public SearchTopicLabel HostPerformance => new SearchTopicLabel { Title = "Theme HostPerformance" };
}
