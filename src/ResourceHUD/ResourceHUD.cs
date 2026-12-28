using System;
using UnityEngine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Storage;
using Brix.Game.Components;
using Brix.Game.Semantique;
using Brix.External.Factories;
using Brix.Lifecycle.Pooling;
using UnityEngine.Networking;
using Brix.UI.Icons;

public sealed class ResourceHUD : MonoBehaviour {
 Component owner;
 CompoundRecepteur inventory;
 const string Pref="ResourceHUD.";
 bool ready;
 internal static bool visible;
 internal static int mask,row;
 float next;
 internal static readonly string[] names={"Брёвна","Доски","Камень","Кирпичи","Железная руда","Слитки железа","Ткань","Верёвки","Растения","Стекло","Шестерёнки","Оранжевые кристаллы","Сторожевой маяк","Лечебный маяк","Маяк захвата","Маяк-пилон","Деревянные болты","Железные болты"};
 Adjectif[] keys;
 IconKey[] icons;
 Sprite[] sprites;
 Rect[] coords;
 int[] values;
 string[] counts;
 GUIStyle style;
 static Texture2D plate;
 static readonly Color gold=new Color32(255,199,15,255),dark=new Color32(23,22,21,242),red=new Color32(255,116,82,255);
 public static void Attach(Component owner,Component source){
  if(!owner||!source)return;
  var hud=owner.GetComponent<ResourceHUD>();
  if(!hud)hud=owner.gameObject.AddComponent<ResourceHUD>();
  hud.owner=owner;hud.inventory=(CompoundRecepteur)source;
  LoadSettings();
  hud.ready=false;hud.next=0;
 }
 internal static void LoadSettings(){
  visible=PlayerPrefs.GetInt(Pref+"show",1)!=0;
  int oldMask=PlayerPrefs.GetInt(Pref+"mask",255)&2047;
  int previous=PlayerPrefs.GetInt(Pref+"mask13",oldMask|(3<<11));
  int migrated=(previous&2047)|((previous&4096)>>1)|0xf000;
  mask=PlayerPrefs.GetInt(Pref+"mask16",migrated)&65535;
  if(mask==0)mask=migrated;
  mask=PlayerPrefs.GetInt(Pref+"mask18",mask|(3<<16))&((1<<names.Length)-1);
  if(mask==0)mask=migrated|(3<<16);
  row=Mathf.Clamp(PlayerPrefs.GetInt(Pref+"row",0),0,3);
 }
 internal static void SaveSettings(){
  PlayerPrefs.SetInt(Pref+"show",visible?1:0);
  PlayerPrefs.SetInt(Pref+"mask18",mask);
  PlayerPrefs.SetInt(Pref+"row",row);
  PlayerPrefs.Save();
 }
 static bool playing;
 public static void SetPlaying(bool active){
  playing=active;
  Debug.Log("[ResourceHUD] gameplay "+active);
 }
 bool Mine(){
  if(!playing)return false;
  var u=User.LocalUser;
  if(!u||!owner||!inventory)return false;
  var f=u.faction;
  return f && !f.IsSpectator && f.Storage==owner && (!Online()||Controls(f,u.gameObject));
 }
 void Init(){
  keys=new Adjectif[]{Adjectif.woodBlock,Adjectif.plankBlock,Adjectif.stones,Adjectif.stoneBlock,Adjectif.rawIron,Adjectif.iron,Adjectif.fabric,Adjectif.rope,Adjectif.plant,Adjectif.glass,Adjectif.cog,Adjectif.orangeCrystal,Adjectif.sentinelWardAdj,Adjectif.healingWardAdj,Adjectif.captureWardAdj,Adjectif.pylonWardAdj};
  icons=new IconKey[]{IconKeys._Log,IconKeys._Plank,IconKeys._Raw_Stone,IconKeys._Brick,IconKeys._Raw_Iron,IconKeys._Iron,IconKeys._Fabric,IconKeys._Rope,IconKeys._Plant,IconKeys._Glass_Ingot,IconKeys._Cog,IconKeys._Raw_Orange_Crystal,IconKeys._Sentinel,IconKeys._Healing_Ward,IconKeys._Capture_Stone,IconKeys._Pylon,IconKey.FromString("CSP_WoodBolt"),IconKey.FromString("CSP_IronBolt")};
  sprites=new Sprite[names.Length];coords=new Rect[names.Length];values=new int[names.Length];counts=new string[names.Length];
  Debug.Log("[ResourceHUD] 0.5.0 faction storage connected");
 }
 static bool Online(){return NetworkClient.active||NetworkServer.active;}
 static bool Controls(Faction f,GameObject player){
  return f && !f.IsSpectator && player && f.OwnerSyncList!=null && f.OwnerSyncList.Contains(player);
 }
 readonly int[] totals=new int[names.Length];
 void AddStock(Faction local,Faction source,Description stock){
  if(!source || source!=local || stock==null)return;
  for(int i=0;i<keys.Length;i++){
   var q=stock.Get(keys[i]) as Quantite;
   if(q!=null)totals[i]+=q.valeur;
  }
 }
 bool NetworkStock(Faction local){
  var registry=AutoList.Instance;
  if(!registry || !local)return false;
  var stores=registry.GetInstances(ObjetsDynamiques.Palette);
  if(stores==null)return false;
  Array.Clear(totals,0,totals.Length);
  foreach(var obj in stores){
   if(!obj || !obj.activeInHierarchy)continue;
   var affiliation=obj.GetComponent<AffiliationComponent>();
   if(!affiliation || affiliation.faction!=local)continue;
   var store=obj.GetComponent<Recepteur>();
   if(store)AddStock(local,affiliation.faction,store.ContentDescription);
  }
  Refresh(null);
  return true;
 }
 void Refresh(Description desc){
  BoltSupply.StoredBolts(User.LocalUser.faction,out totals[keys.Length],out totals[keys.Length+1]);
  for(int i=0;i<names.Length;i++){
   int n=totals[i];
   if(i<keys.Length && desc!=null){var q=desc.Get(keys[i]) as Quantite;n=q==null?0:q.valeur;}
   if(counts[i]==null||values[i]!=n){values[i]=n;counts[i]=n.ToString();}
   if(!sprites[i] && icons[i]!=null){
    var s=icons[i].Get64();if(!s)s=icons[i].Get32();
    if(!s)continue;
    var uv=UnityEngine.Sprites.DataUtility.GetOuterUV(s);
    coords[i]=Rect.MinMaxRect(uv.x,uv.y,uv.z,uv.w);sprites[i]=s;
   }
  }
 }
 void OnDisable(){ready=false;next=0;}
 void Update(){
  if(!Mine()){ready=false;next=0;return;}
  if(!visible||Time.unscaledTime<next)return;
  next=Time.unscaledTime+0.25f;
  if(keys==null)Init();
  if(Online()){
   next=Time.unscaledTime+0.5f;
   ready=NetworkStock(User.LocalUser.faction);
   return;
  }
  var desc=inventory.ContentDescription;
  if(desc==null){ready=false;return;}
  Refresh(desc);ready=true;
 }
 void Box(Rect r,Color color){GUI.color=color;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=Color.white;}
 void Text(Rect r,string s,Color c,int size,TextAnchor anchor){
  style.alignment=anchor;style.fontSize=size;style.normal.textColor=c;GUI.Label(r,s,style);
 }
 static Texture2D Plate(){
  if(plate)return plate;
  plate=new Texture2D(48,48,TextureFormat.RGBA32,false);
  plate.wrapMode=TextureWrapMode.Clamp;
  plate.hideFlags=HideFlags.HideAndDontSave;
  var pixels=new Color32[48*48];
  for(int y=0;y<48;y++)for(int x=0;x<48;x++){
   int dx=Math.Min(x,47-x),dy=Math.Min(y,47-y);
   int edge=Math.Min(Math.Min(dx,dy),dx+dy-6);
   if(edge<0)continue;
   Color32 c=edge==0?new Color32(255,244,209,255):new Color32(233,219,182,255);
   pixels[y*48+x]=c;
  }
  plate.SetPixels32(pixels);plate.Apply(false,true);return plate;
 }
 static readonly Color violet=new Color32(238,115,255,255),azure=new Color32(63,216,255,255);
 static readonly Texture2D[] facets=new Texture2D[2];
 static Texture2D Facet(int id){
  if(facets[id])return facets[id];
  var tex=new Texture2D(64,64,TextureFormat.RGBA32,false);
  tex.hideFlags=HideFlags.HideAndDontSave;
  tex.wrapMode=TextureWrapMode.Clamp;
  var pixels=new Color32[4096];
  for(int y=0;y<64;y++)for(int x=0;x<64;x++){
   float dx=(x-31.5f)/15.4f,dy=(y-41f)/15.7f;
   if(Mathf.Abs(dx)+Mathf.Abs(dy)>1f)continue;
   float light=dx<0?(dy>0?.66f:.23f):(dy>0?.36f:.02f);
   var color=Color.Lerp(id==0?new Color32(196,48,255,255):new Color32(0,177,255,255),Color.white,light);
   color.a=.81f;pixels[y*64+x]=color;
  }
  tex.SetPixels32(pixels);tex.Apply(false,true);facets[id]=tex;return tex;
 }
 static readonly float[] gain={1.65f,1.52f,1.55f,1.22f,1f,1f,1.75f,1.75f,1f,1f,1.44f,1f,1f,1.26f,1f,1f};
 static readonly Material[] lights=new Material[gain.Length];
 static Material Lighting(int i){
  if(i>=gain.Length || gain[i]==1f)return null;
  if(lights[i])return lights[i];
  var shader=Shader.Find("Sprites/Default");
  if(!shader||!shader.isSupported)return null;
  var mat=new Material(shader);
  mat.hideFlags=HideFlags.HideAndDontSave;
  float g=gain[i];
  mat.SetColor("_Color",new Color(g,g,g,1));
  lights[i]=mat;
  return mat;
 }
 void Icon(int i,Rect r){
  Color accent=i==14?violet:i==15?azure:Color.white;
  GUI.color=Color.Lerp(Color.white,accent,.54f);
  GUI.DrawTexture(r,Plate());
  GUI.color=Color.white;
  if(!sprites[i]){Text(r,names[i].Substring(0,1),dark,15,TextAnchor.MiddleCenter);return;}
  // Use the sprite UVs directly, including on graphics backends with flipped render targets.
  var item=new Rect(r.x+1,r.y+1,r.width-2,r.height-2);
  if(Event.current.type==EventType.Repaint){
   var mat=Lighting(i);
   if(mat)Graphics.DrawTexture(item,sprites[i].texture,coords[i],0,0,0,0,Color.white,mat);
   else GUI.DrawTextureWithTexCoords(item,sprites[i].texture,coords[i],true);
  }
  GUI.color=Color.white;
  if(i==14 || i==15){GUI.DrawTexture(item,Facet(i-14));Box(new Rect(r.x+3,r.yMax-3,r.width-6,3),accent);}
 }
 void OnGUI(){
  if(!visible||!ready||!Mine())return;
  var old=GUI.matrix;var tint=GUI.color;var depth=GUI.depth;
  try{
   GUI.depth=-500;
   if(style==null){style=new GUIStyle(GUI.skin.label);style.fontStyle=FontStyle.Bold;style.padding=new RectOffset(0,0,0,0);}
   int total=0;for(int i=0;i<names.Length;i++)if((mask&(1<<i))!=0)total++;
   float width=total*76+12;
   float scale=Mathf.Min(Mathf.Clamp(Screen.height/1080f,0.84f,1.55f),Screen.width*0.78f/width);
   GUI.matrix=Matrix4x4.TRS(new Vector3(Mathf.Round((Screen.width-width*scale)/2),Mathf.Round(scale*(9+row*54)),0),Quaternion.identity,new Vector3(scale,scale,1));
   Box(new Rect(0,2,width,43),new Color(0,0,0,.32f));Box(new Rect(0,0,width,42),dark);
   Box(new Rect(0,0,width,2),gold);
   int pos=0,hover=-1;
   var mouse=Event.current.mousePosition;
   for(int i=0;i<names.Length;i++){
    if((mask&(1<<i))==0)continue;
    float x=6+pos++*76;
    if(pos>1)Box(new Rect(x,10,1,24),new Color(1,1,1,.19f));
    if(new Rect(x,2,76,40).Contains(mouse)){hover=i;Box(new Rect(x,2,76,40),new Color(1,.75f,0,.13f));}
    Icon(i,new Rect(x+4,5,34,34));
    Text(new Rect(x+38,2,38,40),counts[i],values[i]<3?red:gold,counts[i].Length>4?11:counts[i].Length==4?14:16,TextAnchor.MiddleCenter);
   }
   if(hover>=0){
    float x=Mathf.Clamp(mouse.x-113,-(Screen.width/scale-width)/2+4,width+(Screen.width/scale-width)/2-232);
    Box(new Rect(x,55,228,76),dark);
    Text(new Rect(x+12,59,204,22),names[hover],gold,14,TextAnchor.MiddleLeft);
    Text(new Rect(x+12,81,204,21),"На складах фракции  "+counts[hover],Color.white,13,TextAnchor.MiddleLeft);
    Text(new Rect(x+12,104,204,20),"F10   Настройки ресурсов",new Color(.75f,.75f,.75f),12,TextAnchor.MiddleLeft);
   }
  }finally{GUI.color=tint;GUI.matrix=old;GUI.depth=depth;}
 }
}
