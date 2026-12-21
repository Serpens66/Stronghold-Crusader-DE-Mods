using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using static VanillaQoL.PartyMenu;

namespace VanillaQoL
{
    internal static partial class Blueprint
    {
        private static readonly Dictionary<string,short[]> builtin=new Dictionary<string,short[]>();
        private static readonly HashSet<int> accents=new HashSet<int>();
        private static readonly string[] lords="Rat Snake Pig Wolf Saladin Caliph Sultan Richard Frederick Phillip Wazir Emir Nizar Sheriff Marshal Abbot Jewel Sentinel Nomad Kahinah Canary Trader Sergeant Lioness Croc Baldwin Bullseye Surgeon Baibars".Split(' ');
        private static int page;
        private static string chosen;
        private const int Rows=7;

        private static void AddBuiltin()
        {
            builtin.Clear();
            for(int i=0;i<lords.Length;i++)
            {
                if(!LordChoices.Owned(i)) continue;
                for(int slot=0;slot<8;slot++)
                {
                    short[] raw;
                    try { raw=AIVLoader.getAIVData(i,slot,false,false); }
                    catch(IndexOutOfRangeException) { break; }
                    if(raw==null || raw.Length<6) continue;
                    string key="Vanilla "+lords[i]+" "+(slot+1);
                    builtin.Add(key,raw);
                    catalog.Add(key);
                }
            }
        }

        private static List<AivJsonFrame> Decode(short[] raw)
        {
            int cursor=1;
            int Next()
            {
                if((uint)cursor>=raw.Length) throw new FormatException("Incomplete AIV");
                return raw[cursor++];
            }
            int pauses=Next();
            if(pauses<0) throw new FormatException("Invalid pause count");
            cursor+=pauses;
            int count=Next();
            var frames=new List<AivJsonFrame>();
            for(int i=0;i<count;i++)
            {
                int type=Next(),n=type<0?Next():1;
                if(n<0 || n>raw.Length-cursor) throw new FormatException("Invalid AIV length");
                var positions=new List<int>(n);
                for(int j=0;j<n;j++) positions.Add(Next());
                frames.Add(new AivJsonFrame{itemType=Math.Abs(type),tilePositionOfsets=positions});
            }
            return frames;
        }

        internal static void Menu()
        {
            try
            {
                string previous=selected<catalog.Count?catalog[selected]:null;
                Discover();
                selected=Math.Max(0,catalog.IndexOf(previous));
                page=selected/Rows;
                PartyMenu.Show(Options);
            }
            catch(Exception e) { Plugin.Log.LogError(e); }
        }
        private static void Options()
        {
            int pages=Math.Max(1,(catalog.Count+Rows-1)/Rows);
            Title(T("Baupläne","Blueprints")+"   "+(page+1)+" / "+pages);
            Item("‹  "+T("Zurück","Previous"),()=>{page=(page+pages-1)%pages; Refresh();});
            for(int i=page*Rows;i<Math.Min(catalog.Count,(page+1)*Rows);i++)
            {
                var path=catalog[i];
                var label=builtin.ContainsKey(path)?path:T("Lokal ","Local ")+Path.GetFileName(Path.GetDirectoryName(path))+"/"+Path.GetFileNameWithoutExtension(path);
                Item(label,()=>{chosen=path; PartyMenu.Close(); Request();});
            }
            Item(T("Weiter","Next")+"  ›",()=>{page=(page+1)%pages; Refresh();});
            Item(T("Größe","Size")+"  "+Mathf.RoundToInt(scale*100)+" %  +",()=>{scale=scale>=1.99f?.25f:Math.Min(2,scale+.25f); Redraw();});
            Item(T("Deckkraft","Opacity")+"  "+Mathf.RoundToInt(opacity*100)+" %  +",()=>{opacity=opacity>=.99f?.1f:Math.Min(1,opacity+.1f); Redraw();});
            if(plan!=null) Item(T("Plan ausblenden","Hide plan"),()=>{Close();PartyMenu.Close();});
        }
        private static void Redraw()
        {
            if(plan!=null && GameMap.instance!=null) Render(GameMap.instance);
            Refresh();
        }

        // Silhouettes share the tile mesh, without additional scene objects or UI hits.
        private static void Symbol(Vector3 c,AivMapperInfo info,List<Vector3> vertices,List<Color> colors,List<int> indices)
        {
            bool keep=info.Category==AivItemCategory.Keep;
            bool fort=info.VisualGroup==AivVisualGroup.Defense || keep;
            float size=scale*(keep?.65f:.33f);
            var tint=keep?Color.yellow:Color.white;
            tint.a=opacity;
            void Triangle(float x,float y,float a,float b,float u,float v)
            {
                int k=vertices.Count;
                vertices.Add(c+new Vector3(x,y)*size);
                vertices.Add(c+new Vector3(a,b)*size);
                vertices.Add(c+new Vector3(u,v)*size);
                for(int j=0;j<3;j++){colors.Add(tint);indices.Add(k+j);}
            }
            Triangle(-1,-.5f,-1,.4f,1,.4f);
            Triangle(-1,-.5f,1,.4f,1,-.5f);
            if(fort)
                for(int j=-1;j<=1;j++) Triangle(j*.8f-.2f,.4f,j*.8f,1,j*.8f+.2f,.4f);
            else Triangle(-1,.4f,0,1.3f,1,.4f);
        }
    }
}
