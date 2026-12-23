using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Input;
using System.Xml.Linq;
using Noesis;
using CrusaderDE;

namespace Shared
{
    internal static class CoopAiSelectionRules
    {
        // SHCDESE.Interop.AILords.SK_X1 - 1. Vanilla has zero-based lord indices.
        internal const int FirstCustomLordType = 29;
    }
}

namespace VanillaQoL
{
    internal class UiCommand : ICommand
    {
        readonly Action execute;
        readonly Func<bool> enabled;
        public UiCommand(Action execute, Func<bool> enabled=null) { this.execute=execute; this.enabled=enabled; }
        public event System.EventHandler CanExecuteChanged;
        public void Changed() => CanExecuteChanged?.Invoke(this,System.EventArgs.Empty);
        public bool CanExecute(object parameter) => enabled==null || enabled();
        public void Execute(object parameter)
        {
            try { if(CanExecute(parameter)) execute(); }
            catch(Exception e) { Plugin.Log.LogError(e); }
        }
    }

    internal static class OriginalUi
    {
        static readonly System.Reflection.Assembly assembly=typeof(OriginalUi).Assembly;
        static readonly Dictionary<string,Dictionary<string,string>> texts=new Dictionary<string,Dictionary<string,string>>();
        static string Read(string resource)
        {
            using(var stream=assembly.GetManifestResourceStream(resource) ?? throw new FileNotFoundException(resource))
            using(var reader=new StreamReader(stream)) return reader.ReadToEnd();
        }

        internal static string Text(string package,string key)
        {
            var locale=(FatControler.locale??"").Replace("-","").ToLowerInvariant();
            string prefix="Original."+package+".";
            string cacheKey=prefix+locale;
            if(!texts.TryGetValue(cacheKey,out var map))
            {
                map=new Dictionary<string,string>();
                foreach(string code in new[]{"enus",locale})
                {
                    string resource=assembly.GetManifestResourceNames().FirstOrDefault(n=>n.StartsWith(prefix,StringComparison.Ordinal)
                        && n.Substring(prefix.Length).Replace("-","").ToLowerInvariant()==code+".txt");
                    if(resource==null) continue;
                    foreach(var line in Read(resource).Split('\n'))
                    {
                        int sep=line.IndexOf('=');
                        if(sep>0) map[line.Substring(0,sep).Trim()]=line.Substring(sep+1).TrimEnd('\r').Replace("\\n","\n");
                    }
                }
                texts[cacheKey]=map;
            }
            return map.TryGetValue(key,out string result)?result:key;
        }

        internal static FrameworkElement Element(string file,string id,FrameworkElement host,Action<XElement> adapt=null)
        {
            return Parse(file,id,host,adapt) as FrameworkElement ?? throw new InvalidDataException(id);
        }

        internal static object Parse(string file,string id,FrameworkElement host,Action<XElement> adapt=null)
        {
            var markup=Markup(file,id,UnityEngine.Screen.height,adapt);
            // Detached XAML has no ancestor lookup during ParseXaml. Expose only
            // missing resources from this exact host for the synchronous parse.
            var resources=GUI.GetApplicationResources();
            var added=new List<string>();
            try
            {
                foreach(System.Text.RegularExpressions.Match match in
                    System.Text.RegularExpressions.Regex.Matches(markup,@"\{StaticResource\s+([^}]+)\}"))
                {
                    var key=match.Groups[1].Value.Trim();
                    if(resources.Contains(key))continue;
                    var value=host.TryFindResource(key);
                    if(value==null)continue; // Styles defined inside the fragment resolve there.
                    resources.Add(key,value);
                    added.Add(key);
                }
                return GUI.ParseXaml(markup) ?? throw new InvalidDataException(id);
            }
            finally
            {
                for(int i=added.Count-1;i>=0;i--)resources.Remove(added[i]);
            }
        }

        internal static string Markup(string file,string id,int h,Action<XElement> adapt)
        {
            XNamespace x="http://schemas.microsoft.com/winfx/2006/xaml";
            XNamespace ui="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            var doc=XDocument.Parse(Read("Original."+file+".xaml"));
            var root=new XElement(id=="CustomLordColumns" ? doc.Descendants("GridView").Single() :
                doc.Descendants().Single(e=>(string)e.Attribute(x+"Name")==id));
            adapt?.Invoke(root);
            root.SetAttributeValue(XNamespace.Xmlns+"x",x.NamespaceName);
            root.SetAttributeValue(XNamespace.Xmlns+"local","clr-namespace:CrusaderDE");
            root.SetAttributeValue(XNamespace.Xmlns+"shared","clr-namespace:Shared;assembly=VanillaQoL");
            foreach(var e in root.DescendantsAndSelf())
            {
                foreach(var attr in e.Attributes().Where(a=>!a.IsNamespaceDeclaration).ToArray())
                {
                    if(attr.Name.NamespaceName.EndsWith("assembly=APIShared")){
                        e.SetAttributeValue(XName.Get(attr.Name.LocalName,"clr-namespace:APIShared.ModSettings;assembly=VanillaQoL"),attr.Value);
                        attr.Remove();
                    }else if(attr.Value.Contains(":ToolTipPresentation.Automatic")){
                        attr.Value=attr.Value.Contains("FontSize")?(h>=1800?"45":h>=1300?"30":"23"):(h>=1800?"1380":h>=1300?"1020":"780");
                    }
                }
                if(e.Name.Namespace==XNamespace.None) e.Name=ui+e.Name.LocalName;
                foreach(var a in e.Attributes().Where(a=>a.Name.NamespaceName.EndsWith("assembly=BugfixesAndQoL")).ToArray())
                {
                    e.SetAttributeValue(XName.Get(a.Name.LocalName,"clr-namespace:Shared;assembly=VanillaQoL"),a.Value);
                    a.Remove();
                }
            }
            return root.ToString(SaveOptions.DisableFormatting);
        }
    }
}
