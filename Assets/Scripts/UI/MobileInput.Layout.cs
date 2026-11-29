using System.Collections.Generic;
using UnityEngine;

namespace SaltLine
{
    public sealed partial class MobileInput
    {
        public static readonly string[] Keys={"开火","开镜","跳跃","下蹲","换弹","冲刺","主武器","手枪","刀具","摇杆"};
        const int LayoutSlots=3;
        static readonly KeyLayout[][] savedLayouts=new KeyLayout[LayoutSlots][];
        static int layoutSlot=-1;
        static int editorKey;
        static bool draggingKey;
        static Vector2 dragBias;
        Texture2D[] glyphs;

        struct KeyLayout
        {
            public Vector2 Position;
            public float Scale;
            public bool Hidden;
            public bool Moved;
        }

        struct Stroke
        {
            public Vector2 Start, End;
            public Stroke(float x,float y,float a,float b)
            { Start=new Vector2(x,y);End=new Vector2(a,b); }
        }

        static string Pref(int slot,int key) => $"hudLayout.{slot}.{key}";
        static int Slot
        {
            get
            {
                if(layoutSlot<0)layoutSlot=Mathf.Clamp(PlayerPrefs.GetInt("hudLayoutSlot",0),0,LayoutSlots-1);
                return layoutSlot;
            }
            set
            {
                layoutSlot=value;
                PlayerPrefs.SetInt("hudLayoutSlot",value);
                layoutFrame=-1;
            }
        }

        static KeyLayout[] SavedLayout
        {
            get
            {
                if(savedLayouts[Slot]!=null)return savedLayouts[Slot];
                var data=new KeyLayout[Keys.Length];
                for(int i=0;i<Keys.Length;i++)
                {
                    string key=Pref(Slot,i);
                    data[i]=new KeyLayout {
                      Moved=PlayerPrefs.HasKey(key+".x"),
                      Position=new Vector2(PlayerPrefs.GetFloat(key+".x"),PlayerPrefs.GetFloat(key+".y")),
                      Scale=Mathf.Clamp(PlayerPrefs.GetFloat(key+".scale",1f),.65f,2.2f),
                      Hidden=PlayerPrefs.GetInt(key+".hidden")==1
                    };
                }
                savedLayouts[Slot]=data;
                return data;
            }
        }

        static Rect PlaceKey(Rect original,Rect area,int index)
        {
            KeyLayout config=SavedLayout[index];
            if(config.Hidden && index!=9)return Rect.zero;
            Vector2 size=original.size*config.Scale;
            Vector2 center=config.Moved?area.position+Vector2.Scale(area.size,config.Position):original.center;
            center.x=Mathf.Clamp(center.x,area.xMin+size.x/2f,area.xMax-size.x/2f);
            center.y=Mathf.Clamp(center.y,area.yMin+size.y/2f,area.yMax-size.y/2f);
            return Centered(center.x,center.y,size.x,size.y);
        }

        static void SaveKey(int i,KeyLayout config)
        {
            SavedLayout[i]=config;
            string key=Pref(Slot,i);
            if(config.Moved)
            {
                PlayerPrefs.SetFloat(key+".x",config.Position.x);
                PlayerPrefs.SetFloat(key+".y",config.Position.y);
            }
            PlayerPrefs.SetFloat(key+".scale",config.Scale);
            PlayerPrefs.SetInt(key+".hidden",config.Hidden?1:0);
            layoutFrame=-1;
        }

        static void ResetLayout()
        {
            for(int i=0;i<Keys.Length;i++)
            {
                string key=Pref(Slot,i);
                PlayerPrefs.DeleteKey(key+".x");
                PlayerPrefs.DeleteKey(key+".y");
                PlayerPrefs.DeleteKey(key+".scale");
                PlayerPrefs.DeleteKey(key+".hidden");
            }
            savedLayouts[Slot]=null;
            layoutFrame=-1;
            PlayerPrefs.Save();
        }

        public void DrawLayoutEditor(float w,float h)
        {
            if(disc==null){disc=CircleMask(false);rim=CircleMask(true);CreateGlyphs();}
            float footer=h-61;
            for(int i=0;i<LayoutSlots;i++)
                if(GUI.Button(new Rect(23+i*104,footer,96,43),$"布局 {i+1}"+(Slot==i?" ✓":""))) {Slot=i;PlayerPrefs.Save();}
            if(GUI.Button(new Rect(w-126,footer,101,43),"恢复默认"))ResetLayout();
            float header=93;
            float tab=(w-48)/Keys.Length;
            for(int i=0;i<Keys.Length;i++)
                if(GUI.Button(new Rect(24+i*tab,header,tab-4,42),Keys[i],i==editorKey?GUI.skin.box:GUI.skin.button))editorKey=i;
            KeyLayout selected=SavedLayout[editorKey];
            GUI.Label(new Rect(24,146,110,33),"按钮大小");
            float size=GUI.HorizontalSlider(new Rect(135,157,140,26),selected.Scale,.65f,2.2f);
            bool visible=editorKey==9 || GUI.Toggle(new Rect(298,146,116,35),!selected.Hidden,"显示按钮");
            GUI.Label(new Rect(430,146,79,35),"透明度");
            float currentAlpha=PlayerPrefs.GetFloat("hudAlpha",.68f);
            float alpha=GUI.HorizontalSlider(new Rect(512,157,116,24),currentAlpha,.24f,1f);
            if(!Mathf.Approximately(alpha,currentAlpha))PlayerPrefs.SetFloat("hudAlpha",alpha);
            if(!Mathf.Approximately(size,selected.Scale) || visible==selected.Hidden)
            {
                selected.Scale=size;
                selected.Hidden=!visible;
                SaveKey(editorKey,selected);
            }

            var board=new Rect(24,191,w-48,h-270);
            Color before=GUI.color;
            Tint(board,Texture2D.whiteTexture,Glass,1f);
            TouchLayout preview=TouchLayout.Create(new Rect(0,0,Screen.safeArea.width,Screen.safeArea.height));
            Event ev=Event.current;
            for(int i=0;i<Keys.Length;i++)
            {
                Rect key=preview.GetKey(i);
                if(key.width<=0f)continue;
                Vector2 middle=board.position+new Vector2(key.center.x/preview.Safe.width*board.width,
                    (1f-key.center.y/preview.Safe.height)*board.height);
                float diameter=key.height*board.height/preview.Safe.height;
                float shapeWidth=key.width/key.height*diameter;
                Rect hit=Centered(middle.x,middle.y,shapeWidth,diameter);
                Tint(hit,disc,i==editorKey?Active:Edge,i==editorKey?.9f:.33f);
                Tint(hit,rim,i==editorKey?Active:Edge,.9f);
                Tint(Centered(middle.x,middle.y,diameter*.59f,diameter*.59f),glyphs[i],
                    i==editorKey?Glass:Color.white,alpha);
                if(ev.type==EventType.MouseDown && hit.Contains(ev.mousePosition))
                {
                    editorKey=i;
                    draggingKey=true;
                    dragBias=middle-ev.mousePosition;
                    ev.Use();
                }
            }
            if(draggingKey && ev.type==EventType.MouseDrag)
            {
                Vector2 relative=ev.mousePosition+dragBias-board.position;
                selected=SavedLayout[editorKey];
                selected.Position=new Vector2(Mathf.Clamp01(relative.x/board.width),
                    1f-Mathf.Clamp01(relative.y/board.height));
                selected.Moved=true;
                SaveKey(editorKey,selected);
                ev.Use();
            }
            if(ev.type==EventType.MouseUp && draggingKey)
            {
                draggingKey=false;
                PlayerPrefs.Save();
                ev.Use();
            }
            GUI.color=before;
        }

        void CreateGlyphs()
        {
            const int size=56;
            glyphs=new Texture2D[Keys.Length];
            for(int icon=0;icon<glyphs.Length;icon++)
            {
                List<Stroke> path=IconPath(icon);
                var pixels=new Color32[size*size];
                for(int y=0;y<size;y++)
                    for(int x=0;x<size;x++)
                    {
                        float coverage=0;
                        Vector2 point=new Vector2(x,y);
                        foreach(var segment in path)
                        {
                            Vector2 edge=segment.End-segment.Start;
                            float t=Mathf.Clamp01(Vector2.Dot(point-segment.Start,edge)/edge.sqrMagnitude);
                            coverage=Mathf.Max(coverage,Mathf.Clamp01(2.55f-Vector2.Distance(point,segment.Start+t*edge)));
                        }
                        pixels[y*size+x]=new Color32(255,255,255,(byte)(coverage*255));
                    }
                var texture=new Texture2D(size,size,TextureFormat.RGBA32,false);
                texture.SetPixels32(pixels);
                texture.Apply(false,true);
                glyphs[icon]=texture;
            }
        }

        static List<Stroke> IconPath(int icon)
        {
            var path=new List<Stroke>();
            void Line(float x,float y,float a,float b) => path.Add(new Stroke(x,y,a,b));
            void Arc(float radius,float offset,int turns,float cx=27.5f,float cy=27.5f)
            {
                Vector2 last=Vector2.zero;
                for(int i=0;i<=turns;i++)
                {
                    float a=offset+i*Mathf.PI/10f;
                    var p=new Vector2(cx+Mathf.Cos(a)*radius,cy+Mathf.Sin(a)*radius);
                    if(i>0)Line(last.x,last.y,p.x,p.y);
                    last=p;
                }
            }
            switch(icon)
            {
                case 0:
                    Arc(17,0,20);Arc(5,0,20);Line(5,28,11,28);Line(44,28,50,28);
                    break;
                case 1:
                    Arc(18,0,20);Line(28,5,28,19);Line(28,36,28,50);Line(5,28,19,28);Line(36,28,50,28);
                    break;
                case 2:
                    Line(15,33,28,46);Line(28,46,41,33);Line(28,46,28,16);Line(13,10,43,10);
                    break;
                case 3:
                    Arc(4.5f,0,20,31,42);Line(31,36,21,24);Line(21,24,35,20);Line(35,20,38,11);
                    Line(21,24,14,15);Line(14,15,25,12);Line(26,30,39,28);
                    break;
                case 4:
                    Arc(16,.6f,16);Line(43,36,34,35);Line(43,36,43,44);
                    break;
                case 5:
                    Line(12,39,28,50);Line(28,50,44,39);Line(12,28,28,39);Line(28,39,44,28);
                    Line(12,17,28,28);Line(28,28,44,17);
                    break;
                case 6:
                    Line(5,24,14,33);Line(14,33,45,33);Line(39,30,52,30);Line(5,24,21,24);
                    Line(21,24,26,31);Line(27,28,27,18);Line(27,18,34,18);Line(34,18,32,29);
                    break;
                case 7:
                    Line(11,35,44,35);Line(44,35,44,29);Line(44,29,29,29);Line(29,29,23,18);
                    Line(23,18,14,18);Line(14,18,18,30);Line(18,30,11,30);Line(11,30,11,35);
                    break;
                default:
                    Line(12,15,23,26);Line(21,29,27,23);Line(25,25,44,43);Line(44,43,36,40);
                    Line(36,40,22,29);Line(19,27,13,20);
                    break;
            }
            if(icon==9)
            {
                path.Clear();
                Arc(19,0,20);Arc(7,0,20);
                Line(28,2,28,8);Line(28,48,28,54);Line(2,28,8,28);Line(48,28,54,28);
            }
            return path;
        }
    }
}
