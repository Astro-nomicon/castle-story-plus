using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using Brix.Game.Components;
using Brix.Game.Semantique;
using Brix.Game.AI;
using Brix.UI.Icons;
using LR=Brix.Lua.LuaCrafting.LuaRecipe;

public static class MaceKit {
 public const int First=PlusRecipes.Mace;
 static RecipeInfo[] parts;
 static RecipeMaker Like(RecipeInfo item,IconKey icon) {
  return new RecipeMaker {Work=item.work,Heat=item.heat,Creates=item.Creates,Icon=icon,Drawing=item.drawing,QteCreated=1,DropOnCompletion=item.DropOnCompletion};
 }
 public static void Register(){
  parts=new RecipeInfo[]{
   Like(CookBook.Sword,IconKey.FromString("CSP_Mace")).With(Adjectif.iron,4).With(Adjectif.plankBlock,1).Make(),
   Like(CookBook.Shield,IconKey.FromString("CSP_WarBelt")).With(Adjectif.rope,1).With(Adjectif.fabric,1).Make(),
   Like(CookBook.Helmet,IconKey.FromString("CSP_WarBoots")).With(Adjectif.rope,2).With(Adjectif.fabric,2).Make()};
 }
 public static void Map(Dictionary<LR,List<RecipeInfo>> forward,Dictionary<RecipeInfo,LR> reverse) {
  for(int i=0;i<3;i++){LR key=(LR)(First+i);forward.Add(key,new List<RecipeInfo>{parts[i]});reverse.Add(parts[i],key);}
  forward.Add((LR)PlusRecipes.MaceKit,new List<RecipeInfo>(parts));Debug.Log("[MaceKit] recipes ready");
 }
 static string Sidebar(string s){
  if(!s.Contains("local SpawnKnight =") || s.Contains("local SpawnMace ="))return s;
  int start=s.IndexOf("local SpawnKnight =");
  int end=s.IndexOf("local SpawnArcher",start);
  int button=s.IndexOf("----button \"Spawn Knight\"");
  int next=button<0?-1:s.IndexOf("----button ",button+10);
  int after=s.IndexOf("SpawnGeomancer()");
  if(start<0 || end<0 || next<0 || after<0)return s;
  int pos=s.IndexOf("\nend",after);
  if(pos<0 || pos<next)return s;
  string action=s.Substring(start,end-start).Replace("SpawnKnight","SpawnMace")
    .Replace("fy_SwordProp)","fy_SwordProp, \"MaceKit\")")
    .Replace("fy_ShieldProp)","fy_ShieldProp, \"MaceKit\")")
    .Replace("fy_KnightHelmetProp)","fy_KnightHelmetProp, \"MaceKit\")");
  string panel=s.Substring(button,next-button).Replace("Spawn Knight","Spawn Mace").Replace("SpawnKnight()","SpawnMace()")
    .Replace("GetLocalized(\"##gamemenu_debug_knight\")","\"Булава\"").Replace("\"knight\"","\"Булава\"").Replace("IconKeys._Knight:Get64()","IconKeys.CSP_MaceKit:Get64()");
  return s.Insert(pos+4,"\n\n"+panel+"\n").Insert(end,action+"\n");
 }
 [ThreadStatic] static Toolbag devBag;
 public static void DevEquip(Toolbag bag,Brix.External.Factories.Factory.AssetKey key,MoonSharp.Interpreter.CallbackArguments args){
  if(args.Count!=3 || args[2].Type!=MoonSharp.Interpreter.DataType.String || args[2].String!="MaceKit"){bag.EquipTool(key);return;}
  Toolbag old=devBag;
  try{devBag=bag;bag.EquipTool(key);}finally{devBag=old;}
 }
 public static void MarkSpawn(GameObject o,Toolbag bag,Brix.External.Factories.Factory.AssetKey key){
  if(!o || parts==null)return;
  int k=key==parts[0].Creates?0:key==parts[1].Creates?1:key==parts[2].Creates?2:-1;
  if(k<0)return;
  var part=o.GetComponent<MacePart>();
  if(!devBag || devBag!=bag){if(part)part.ResetPart();return;}
  if(!part)part=o.AddComponent<MacePart>();
  part.Setup(k);Debug.Log("[MaceKit] developer equip "+k);
 }
 public static Sprite OutputIcon(Sprite original,FurnaceOverheadDisplayDriver driver,string name,int count){
  if(count<=0 || !driver || !driver.GetComponent<RecipeDisplay>())return original;
  int k=SlotIndex(name);if(k<0)return original;
  foreach(var entry in driver.recepteur.StoredItems){
   var obj=entry.GameObject;if(!obj)continue;
   var part=obj.GetComponent<MacePart>();if(part && part.kind==k)return Icon(k);
  }
  return original;
 }
 // Network revision 1. Initial snapshots and updates use the same tagged byte.
 const uint GearDirty=4u;
 [ThreadStatic] static Recipe pendingCraft;
 public static GameObject SpawnCraft(Brix.External.Factories.Factory.AssetKey key,Brix.Game.Faction faction,Vector3 position,Quaternion rotation,GameObject owner,bool active,Recipe recipe){
  var previous=pendingCraft;
  try{
   pendingCraft=recipe;
   var result=Brix.Transactions.Transactor.SpawnUNet(key,faction,position,rotation,owner,active);
   if(pendingCraft!=null)BeforeSpawn(result,key);
   return result;
  }finally{pendingCraft=previous;}
 }
 public static void BeforeSpawn(GameObject obj,Brix.External.Factories.Factory.AssetKey key){
  var recipe=pendingCraft;
  if(recipe==null || recipe.Creates!=key || !obj)return;
  pendingCraft=null;
  Spawn(obj,recipe);
 }
 public static bool WriteGear(bool sent,Tool tool,UnityEngine.Networking.NetworkWriter writer,bool initial,uint dirty){
  if(!initial && (dirty&GearDirty)==0)return sent;
  writer.Write((byte)(0xA0|SaveKind(tool)));
  return true;
 }
 public static void ReadGear(Tool tool,UnityEngine.Networking.NetworkReader reader,bool initial,uint dirty){
  if(!initial && (dirty&GearDirty)==0)return;
  int encoded=reader.ReadByte();
  if((encoded&0xfc)!=0xA0)throw new InvalidDataException("Mace Kit network mismatch. Use the same version on host and clients.");
  if(UnityEngine.Networking.NetworkServer.active && tool.isServer)return;
  int marker=encoded&3;
  if(!initial && SaveKind(tool)==marker)return;
  LoadKind(tool,marker);
 }
 static void SyncGear(Component obj){
  if(!UnityEngine.Networking.NetworkServer.active)return;
  Tool t=obj as Tool;if(!t)t=obj.GetComponent<Tool>();
  if(t && t.isServer)t.SetDirtyBit(GearDirty);
 }
 public static int SaveKind(Component tool){
  var piece=tool.GetComponent<MacePart>();
  return piece && piece.kind>=0 && piece.kind<3?piece.kind+1:0;
 }
 public static void LoadKind(Component tool,int marker){
  if(!tool)return;
  var piece=tool.GetComponent<MacePart>();
  if(marker<1 || marker>3){
   if(!piece || piece.kind<0)return;
   piece.ResetPart();
  }else{
   if(!piece)piece=tool.gameObject.AddComponent<MacePart>();
   piece.Setup(marker-1);
   piece.restoreOwner=true;SyncGear(tool);
   Debug.Log("[MaceKit] restored part "+marker);
  }
  // Both save loading and network snapshots can set the marker after slot activation.
  var rack=tool.GetComponentInParent<MaceRack>();
  if(rack)rack.Mark();
 }
 public static bool Immune(Component target){
  if(!target)return false;
  var timer=target.GetComponent<MaceImmunity>();
  return timer && Time.time<timer.until;
 }
 public static int Requested(int reaction,GameObject attacker,Component target){
  if(reaction!=4 || !HasMace(attacker) || !Immune(target))return reaction;
  return 1;
 }
 public static void Knocked(Component target,int result,GameObject attacker){
  if(result!=4 || !target || !HasMace(attacker))return;
  var t=target.GetComponent<MaceImmunity>();
  if(!t)t=target.gameObject.AddComponent<MaceImmunity>();
  t.until=Time.time+(Heavy(target as Brix.Game.AI.Damage.IDamageReceiver)?10f:5f);
 }
 public static int ResolvePush(int resolved,int requested,GameObject attacker){
  const int smash=(int)Brix.Game.AI.Damage.DamageReaction.Smash;
  if(requested==smash && resolved>=0 && resolved<smash && HasMace(attacker))return smash;
  return resolved;
 }
 public static int PredictPush(int resolved,MeleeAttack hit){
  if(hit==null || hit.Attack==null)return resolved;
  if(Immune(hit.Target as Component) && HasMace(hit.Attacker))return resolved==4?1:resolved;
  return ResolvePush(resolved,(int)hit.Attack.Reaction,hit.Attacker);
 }
 // Job identifies the loadout. Occupation.Type still drives melee orders.
 public const int MacemanId=7;
 public static Occupation.Job ResolveJob(Occupation.Job job,Occupation owner){
  if(job!=Occupation.Job.Knight && (int)job!=MacemanId)return job;
  var profession=owner.Profession;
  var bag=profession ? profession.toolbag : null;
  bool mace=bag && bag.RightHand!=null && bag.RightHand.Tool && SaveKind(bag.RightHand.Tool.transform)==1;
  return mace?(Occupation.Job)MacemanId:Occupation.Job.Knight;
 }
 static string Crew(string source){
  const string knight="i = i + Data.Project:GetSelectedFightersCountAtJob(Jobs.Knight)";
  if(source.Contains("Jobs.Maceman"))return source;
  return source.Replace(knight,@"i = i + Data.Project:GetSelectedFightersCountAtJob(Jobs.Maceman)
   if id <= i then return IconKeys.CSP_MacemanSelected:Get64() end
   i = i + Data.Project:GetUnselectedFightersCountAtJob(Jobs.Maceman)
   if id <= i then return IconKeys.CSP_Maceman:Get64() end
   "+knight);
 }
 // TaskbarProjectCrewPanel uses a 32 px slot, with a 16 px face centred inside.
 // Draw a leather brow band with the mace kit's brass trim and steel clasp.
 static Color32 CrewPixel(float x,float y,bool selected){
  float face=x*x/60f+y*y/81f;
  var ink=new Color32(13,10,7,255);
  if(face>1f){
   if(selected && face<1.6f)return new Color32(255,255,255,255);
   return new Color32(0,0,0,0);
  }
  if(face>.71f)return ink;
  float band=y+.014f*x*x;
  if(band>.6f && band<5.4f){
   if(band<1.5f || band>4.5f)return ink;
   float clasp=Math.Abs(x)+Math.Abs(band-3f);
   if(clasp<2.1f)return clasp>1.45f?ink:y>3f?new Color32(247,238,205,255):new Color32(150,160,169,255);
   if(Math.Abs(Math.Abs(x)-4.5f)<.75f && Math.Abs(band-3f)<.75f)return new Color32(255,198,72,255);
   return band>3.6f?new Color32(184,103,41,255):new Color32(112,54,23,255);
  }
  float eye=Math.Abs(x)-2.5f;
  if(eye*eye+(y+1.6f)*(y+1.6f)*.3f<.85f)return ink;
  return y< -5f?new Color32(238,164,1,255):new Color32(255,204,0,255);
 }
 static Sprite CrewIcon(int k){
  const int size=64;
  var t=new Texture2D(size,size,TextureFormat.ARGB32,true);
  t.wrapMode=TextureWrapMode.Clamp;
  var px=new Color32[size*size];
  for(int j=0;j<px.Length;j++)
   px[j]=CrewPixel((j%size+.5f)*.5f-16f,(j/size+.5f)*.5f-16f,k==5);
  t.SetPixels32(px);t.Apply(true,true);
  return Sprite.Create(t,new Rect(0,0,size,size),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect);
 }
 public static string Menu(string s){
  if(s.Contains("_t.GetCrewMemberSprite ="))return Crew(s);
  const string knightCompass="if(_occupationType == OccupationType.Knight) then return IconKeys.Knight:Get64() end";
  if(s.Contains(knightCompass))return s.Replace(knightCompass,"if _panels[id].target.object:GetJob() == Jobs.Maceman then return IconKeys.CSP_Maceman:Get64() end\n"+knightCompass);
  if(s.Contains("local SpawnHalberdier ="))return Sidebar(s);
  const string old="Recipe.KnightKit, Recipe.Cog }";
  if(s.Contains(old))return s.Replace(old,"Recipe.KnightKit, Recipe.Cog, Recipe.MaceKit }");
  if(!s.Contains("_t:Add(Recipe.KnightKit,")||s.Contains("_t:Add(Recipe.MaceKit,"))return s;
  string[] names={"Mace","WarBelt","WarBoots","MaceKit"};
  string[] title={"Булава","Пояс","Сапоги","Снаряжение булавщика"};
  string[] info={"4 слитка железа и 1 доска","1 верёвка и 1 ткань","2 верёвки и 2 ткани","Булавщик сражается без щита. Бьёт на 50% сильнее рыцаря и может отбросить врага."};
  string[] keys={"CSP_Mace","CSP_WarBelt","CSP_WarBoots","CSP_MaceKit"};string extra="";
  for(int i=0;i<4;i++)extra+="_t:Add(Recipe."+names[i]+", {Name = ||\""+title[i]+"\", Info = ||\""+info[i]+"\", Icon = ||(IconKeys."+keys[i]+" or IconKeys._Knight_Kit):Get64()})\n";
  return s.Replace("return _t",extra+"return _t");
 }
 static readonly Sprite[] icons=new Sprite[6];
 static readonly string[] files={"mace","belt","boots","icon"};
 static Stream Resource(string name){return typeof(MaceKit).Assembly.GetManifestResourceStream(name);}
 public static Sprite Icon(int k){
  if(k>=4 && !icons[k])icons[k]=CrewIcon(k);
  if(!icons[k])using(Stream s=Resource(files[k])){
   Texture2D t=new Texture2D(2,2,TextureFormat.ARGB32,false);
   t.LoadImage(new BinaryReader(s).ReadBytes((int)s.Length));
   icons[k]=Sprite.Create(t,new Rect(0,0,t.width,t.height),new Vector2(.5f,.5f),400,0,SpriteMeshType.FullRect);
  }
  return icons[k];
 }
 public static void Preview(RecipeDisplay display,RecipeInfo recipe,GameObject sword,GameObject shield,GameObject helmet){
  int k=recipe==null || parts==null ? -1:Array.IndexOf(parts,recipe);
  MacePreview preview=display.GetComponent<MacePreview>();
  bool ready=false;
  if(recipe==null && display.transform.Find("ProducedItems")!=null){
   var inv=display.GetComponent<Recepteur>();
   if(inv && inv.StoredItems!=null)foreach(var entry in inv.StoredItems){
    GameObject item=entry.GameObject;if(!item)continue;
    var piece=item.GetComponent<MacePart>();
    if(!piece || piece.kind<0)continue;
    k=piece.kind;ready=true;break;
   }
  }
  if(k<0){if(preview)preview.Clear();return;}
  GameObject src=k==0?sword:k==1?shield:helmet;
  if(ready){
   Transform result=display.transform.Find(k==0?"ProducedItems/Sword":k==1?"ProducedItems/Shield":"ProducedItems/Helmet");
   src=result?result.gameObject:null;
  }
  if(!src){if(preview)preview.Clear();return;}
  if(!preview)preview=display.gameObject.AddComponent<MacePreview>();
  preview.Show(src,k,ready);
 }
 public static void Carry(GameObject prop,Toolbag bag,Brix.External.Factories.Factory.AssetKey key){
  if(!prop || !bag)return;
  var old=prop.GetComponent<MaceCarry>();if(old)old.Clear();
  int k=key==Brix.External.Factories.Accessories.HeldSword?0:key==Brix.External.Factories.Accessories.HeldShield?1:key==Brix.External.Factories.Accessories.HeldHelmet?2:-1;
  if(k<0)return;
  var inv=bag.GetComponent<Recepteur>();GameObject item;
  if(!inv || !inv.FirstObject(out item) || !item)return;
  var part=item.GetComponent<MacePart>();
  if(!part || part.kind!=k)return;
  if(!old)old=prop.AddComponent<MaceCarry>();
  old.Show(k);
 }
 static Mesh[] meshes;
 static Material material;
 static Texture2D palette;
 static void Init(){
  if(meshes!=null && meshes[0] && material && palette)return;
  meshes=new Mesh[4];palette=new Texture2D(32,1,TextureFormat.RGBA32,false);palette.filterMode=FilterMode.Point;
  Dictionary<int,int> colors=new Dictionary<int,int>();
  using(BinaryReader r=new BinaryReader(Resource("models"))){
   for(int k=0;k<4;k++){
    int n=r.ReadInt32()*3;Vector3[] v=new Vector3[n];Vector2[] uv=new Vector2[n];int[] idx=new int[n];
    for(int i=0;i<n;i+=3){
     byte a=r.ReadByte(),b=r.ReadByte(),c=r.ReadByte();int key=a*65536+b*256+c;
     if(!colors.ContainsKey(key)){colors[key]=colors.Count;palette.SetPixel(colors[key],0,new Color32(a,b,c,255));}
     for(int j=i;j<i+3;j++){v[j]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());uv[j]=new Vector2((colors[key]+.5f)/32,.5f);idx[j]=j;}
    }
    Mesh mesh=meshes[k]=new Mesh();mesh.name="MaceKit"+k;mesh.vertices=v;mesh.uv=uv;mesh.triangles=idx;mesh.RecalculateNormals();mesh.RecalculateBounds();
   }
  }
  palette.Apply();material=new Material(Shader.Find("Legacy Shaders/Diffuse")??Shader.Find("Standard")??Shader.Find("Unlit/Texture"));material.mainTexture=palette;
 }
 public static GameObject Model(int kind,Transform parent,Vector3 position,Quaternion rotation,Vector3 scale){
  Init();GameObject o=new GameObject("MaceKit"+kind);o.transform.SetParent(parent,false);o.transform.localPosition=position;o.transform.localRotation=rotation;o.transform.localScale=scale;
  o.layer=parent.gameObject.layer;o.AddComponent<MeshFilter>().sharedMesh=meshes[kind];o.AddComponent<MeshRenderer>().sharedMaterial=material;return o;
 }
 public static void Spawn(GameObject o,Recipe recipe){
  if(!o||parts==null)return;
  int i=Array.IndexOf(parts,recipe.Info);
  MacePart p=o.GetComponent<MacePart>();
  if(i<0){if(p)p.ResetPart();return;}
  if(!p)p=o.AddComponent<MacePart>();p.Setup(i);
  Debug.Log("[MaceKit] crafted "+i);
 }
 // The vanilla identifiers of the two sets are identical. Use the actual tool
 // on the shelf, so an emptied rack is reusable without a persistent lock.
 public static bool AcceptGear(Recepteur receiver,object candidate){
  if(receiver.StoredItems==null || receiver.StoredItems.Count==0)return true;
  var obj=candidate as GameObject;
  var descriptor=candidate as IDescriptor;
  if(!obj && descriptor!=null)obj=descriptor.GameObject;
  if(!obj && candidate is Component)obj=((Component)candidate).gameObject;
  if(!obj)return false;
  bool mace=SaveKind(obj.transform)!=0;
  foreach(var item in receiver.StoredItems){
   var other=item.GameObject;
   if(!other || other==obj)continue;
   if((SaveKind(other.transform)!=0)!=mace){
    // Generic capacity queries use the prefab. It has no crafted part marker.
    return descriptor!=null && !mace && Brix.External.Factories.Factory.Peek(descriptor.AssetKey)==obj;
   }
  }
  return true;
 }
 public static GameObject CleanupItem(GameObject prefab,Component goal){
  return goal is CleanUpGoal && goal.GetComponent<Tool>() ? goal.gameObject : prefab;
 }
 // A pre-1.2.1 rack can contain both families. Only a complete trio of
 // the same family is usable, even if the native slot counts look full.
 static int GearMask(ToolRack rack,GameObject[] items){
  int mask=0;
  foreach(var item in rack.recepteur.StoredItems){
   var obj=item.GameObject;if(!obj)continue;
   int slot=SaveKind(obj.transform)-1;
   if(slot<0){
    if(item.AssetKey==CookBook.Sword.Creates)slot=3;
    else if(item.AssetKey==CookBook.Shield.Creates)slot=4;
    else if(item.AssetKey==CookBook.Helmet.Creates)slot=5;
    else continue;
   }
   mask|=1<<slot;
   if(items!=null)items[slot]=obj;
  }
  return mask;
 }
 static int CompleteSet(int mask){
  return (mask&7)==7 ? 0 : (mask&56)==56 ? 3 : -1;
 }
 public static bool FullKit(bool ok,ToolRack rack){
  if(!ok)return false;
  int mask=GearMask(rack,null);
  return (mask&7)==0 || CompleteSet(mask)>=0;
 }
 public static bool Match(bool ok,ToolRack rack,List<GameObject> picked){
  if(!ok || picked==null || picked.Count!=3)return ok;
  int marked=0;
  foreach(var obj in picked)if(obj && SaveKind(obj.transform)!=0)marked++;
  if(marked==0 || marked==3)return true;
  var items=new GameObject[6];
  int first=CompleteSet(GearMask(rack,items));
  picked.Clear();
  if(first<0)return false;
  for(int i=0;i<3;i++)picked.Add(items[first+i]);
  return true;
 }
 public static IconKey MeleeIcon(IconKey original,Component profession){
  return HasMace(profession.gameObject)?IconKey.FromString("CSP_Mace"):original;
 }
 public static bool Costume(GameObject o){
  if(!o)return false;
  var piece=o.GetComponent<MacePart>();
  return piece && (piece.kind==1||piece.kind==2);
 }
 internal static bool HasMace(GameObject unit){
  if(!unit)return false;
  var bag=unit.GetComponent<Toolbag>();
  if(!bag || bag.RightHand==null || !bag.RightHand.Tool)return false;
  var part=bag.RightHand.Tool.GetComponent<MacePart>();
  return part && part.kind==0;
 }
 public static bool Heavy(Brix.Game.AI.Damage.IDamageReceiver target){
  if(target==null)return false;
  var go=target.GameObject;if(!go)return false;
  var labor=go.GetComponent<Labor>();
  var job=labor?labor.Profession:null;
  if(job is Biftron || job is Magitron)return true;
  return go.GetComponent<Biftron>() || go.GetComponent<Magitron>() ||
    go.name.StartsWith("Biftron",StringComparison.OrdinalIgnoreCase) || go.name.StartsWith("Magitron",StringComparison.OrdinalIgnoreCase);
 }
 public static void Strike(AttackTemplate template,int roll,bool immune){
  template.damage*=1.5f;
  bool push=!immune && roll<10;
  template.Reaction=push?Brix.Game.AI.Damage.DamageReaction.Smash:Brix.Game.AI.Damage.DamageReaction.Twitch;
  if(push){template.ForceFactor=3.0f;template.Lift=.35f;}
 }
 static int attackLog;
 public static void TuneInPlace(object value){
  var hit=value as MeleeAttack;
  if(hit==null || hit.Attack==null || !HasMace(hit.Attacker))return;
  hit.Variation=MeleeAttackVariation.BricktronWeapon;
  if(UnityEngine.Networking.NetworkClient.active && !UnityEngine.Networking.NetworkServer.active)return;
  Strike(hit.Attack,UnityEngine.Random.Range(0,100),Immune(hit.Target as Component));
  if(attackLog++<5)Debug.Log("[MaceKit 0.7.0] melee damage="+hit.Attack.damage+" reaction="+hit.Attack.Reaction);
 }
 public static void SlotActive(GameObject slot,bool active,Recepteur target){
  if(slot.activeSelf==active)return;
  slot.SetActive(active);
  RackChanged(target);
 }
 // Only original meshes replaced by MaceKit are registered. Remember the game's
 // latest visibility request, including fog, for unequip and pooled object reuse.
 static readonly Dictionary<Renderer,bool> replaced=new Dictionary<Renderer,bool>();
 public static void SetGearVisibility(Renderer r,bool visible){
  if(replaced.Count!=0 && replaced.ContainsKey(r)){
   replaced[r]=visible;
   visible=false;
  }
  r.enabled=visible;
 }
 internal static bool HideGear(Renderer r){
  if(replaced.ContainsKey(r))return false;
  replaced.Add(r,r.enabled);
  r.enabled=false;
  return true;
 }
 internal static void RestoreGear(List<Renderer> hidden){
  foreach(var r in hidden){
   bool visible;
   if(!replaced.TryGetValue(r,out visible))continue;
   replaced.Remove(r);
   if(r)r.enabled=visible;
  }
  hidden.Clear();
 }
 public static void RackChanged(Component c){
  if(!c)return;
  var rack=c.GetComponent<MaceRack>();if(rack)rack.Mark();
 }
 static int SlotIndex(string name){
  if(name==Adjectif.sword.GetKey().GetInfo().descriptiveName)return 0;
  if(name==Adjectif.shield.GetKey().GetInfo().descriptiveName)return 1;
  if(name==Adjectif.helmet.GetKey().GetInfo().descriptiveName)return 2;
  return -1;
 }
 public static Sprite RackBadge(Sprite original,RecepteurOverheadDisplayDriver driver){
  if(!driver.GetComponent<ToolRack>())return original;
  var inv=driver.recepteur;
  if(!inv || inv.ExcludingAll || inv.StoredItems==null)return original;
  bool mace=false;
  foreach(var entry in inv.StoredItems){
   GameObject o=entry.GameObject;if(!o)continue;
   var part=o.GetComponent<MacePart>();
   if(!part || part.kind<0)return original;
   mace=true;
  }
  return mace?Icon(3):original;
 }
 public static bool IsRack(Component c){return c && c.GetComponent<ToolRack>();}
 public static void Counts(Brix.NewUI.OverheadDisplay.ItemCounts ui,Sprite sprite,int total,string name,RecepteurOverheadDisplayDriver driver){
  var rack=driver.GetComponent<MaceRack>();
  if(!rack && driver.GetComponent<ToolRack>()){Rack(driver.GetComponent<ToolRack>());rack=driver.GetComponent<MaceRack>();}
  int k=rack?SlotIndex(name):-1;
  if(k<0){ui.SetOrAddResource(sprite,total,name);return;}
  int special=0;
  if(total>0)foreach(var entry in driver.recepteur.StoredItems){
   var o=entry.GameObject;if(!o)continue;
   var part=o.GetComponent<MacePart>();if(part && part.kind==k)special++;
  }
  special=Math.Min(total,special);
  if(special>0 || rack.wasSpecial[k])ui.SetOrAddResource(Icon(k),special,"MaceKit."+k);
  if(special==0 || total>special || rack.wasNormal[k])ui.SetOrAddResource(sprite,total-special,name);
  rack.wasSpecial[k]=special>0;rack.wasNormal[k]=total>special;
 }
 public static void Rack(ToolRack rack){
  if(!rack.GetComponent<MaceRack>())rack.gameObject.AddComponent<MaceRack>();
 }
 public static void Put(Toolbag bag,GameObject o){
  if(!o)return;MacePart p=o.GetComponent<MacePart>();if(p && p.kind>=0)p.Wear(bag);
 }
 public static void Take(GameObject o){
  if(!o)return;MacePart p=o.GetComponent<MacePart>();if(p && p.kind>=0)p.Wear(null);var carry=o.GetComponent<MaceCarry>();if(carry)carry.Clear();
 }
}
public sealed class MaceImmunity:MonoBehaviour{
 public float until;
 void OnDisable(){until=0;}
}
public class MacePart:MonoBehaviour{
 public bool restoreOwner;
 void Start(){
  if(!restoreOwner || kind<0)return;
  restoreOwner=false;
  var tool=GetComponent<Tool>();
  if(!tool || !tool.CurrentUser)return;
  var bag=tool.CurrentUser.GetComponent<Toolbag>();
  if(!bag)return;
  if((bag.Head!=null && bag.Head.Tool==gameObject)||(bag.RightHand!=null && bag.RightHand.Tool==gameObject)||(bag.LeftHand!=null && bag.LeftHand.Tool==gameObject)){
   Wear(bag);
   var rebuild=typeof(Toolbag).GetMethod("CompileToolStatistics",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic);
   if(rebuild!=null)rebuild.Invoke(bag,null);
  }
 }
 public int kind=-1;
 List<Renderer> hidden=new List<Renderer>();
 List<GameObject> models=new List<GameObject>();

 void Clear(){foreach(GameObject g in models)if(g){g.SetActive(false);Destroy(g);}models.Clear();}
 readonly List<Renderer> renderers=new List<Renderer>();
 bool changed;
 void Rescan(){
  MaceKit.RestoreGear(hidden);
  GetComponentsInChildren<Renderer>(true,renderers);
  bool active=isActiveAndEnabled;
  for(int i=renderers.Count-1;i>=0;i--){
   var r=renderers[i];
   if(!(r is MeshRenderer || r is SkinnedMeshRenderer) || r.name.StartsWith("MaceKit"))continue;
   if(r.GetComponentInParent<MacePart>()!=this && r.gameObject.activeInHierarchy)continue;
   if(active && MaceKit.HideGear(r))hidden.Add(r);
  }
  changed=false;
 }
 void OnEnable(){changed=true;}
 void OnDisable(){MaceKit.RestoreGear(hidden);renderers.Clear();}
 void OnTransformChildrenChanged(){changed=true;}
 void OnTransformParentChanged(){changed=true;}
 void LateUpdate(){
  if(kind<0)return;
  if(restoreOwner)Start();
  if(changed)Rescan();
 }
 public void ResetPart(){
  kind=-1;restoreOwner=false;Clear();
  MaceKit.RestoreGear(hidden);renderers.Clear();
 }
 public void Setup(int k){
  ResetPart();kind=k;
  Wear(null);
 }
 void Add(Transform t,Vector3 p,float s){models.Add(MaceKit.Model(kind,t,p,Quaternion.identity,Vector3.one*s));}
 public void Wear(Toolbag b){
  Clear();Rescan();
  if(kind==0){
   Transform grip=transform;
   foreach(Renderer r in renderers){
    if(!(r is MeshRenderer))continue;
    var filter=r.GetComponent<MeshFilter>();
    if(filter && filter.sharedMesh && filter.sharedMesh.name=="Sword"){grip=r.transform;break;}
   }
   Add(grip,Vector3.zero,1);return;
  }
  if(!b){if(kind==1)Add(transform,Vector3.zero,1);else foreach(int side in new[]{-1,1})Add(transform,new Vector3(side*.17f,0,0),1);return;}
  if(kind==1){
   var waist=MaceKit.Model(1,b.transform,new Vector3(0,.52f,0),Quaternion.identity,Vector3.one);
   models.Add(waist);
   foreach(var skin in b.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
    if(!skin.sharedMesh || !skin.sharedMesh.name.StartsWith("Bricktron_Skin"))continue;
    var bones=skin.bones;
    for(int i=0;i<bones.Length;i++){
     var spine=bones[i];if(!spine || spine.name!="Bricktron Spine")continue;
     var bind=skin.sharedMesh.bindposes;
     if(i<bind.Length){
      var pose=spine.localToWorldMatrix*bind[i]*skin.transform.worldToLocalMatrix*waist.transform.localToWorldMatrix;
      var point=pose.MultiplyPoint3x4(Vector3.zero);
      if(Vector3.Distance(point,spine.position)<.4f){
       waist.transform.position=point;
       waist.transform.rotation=Quaternion.LookRotation(pose.MultiplyVector(Vector3.forward),pose.MultiplyVector(Vector3.up));
      }
     }
     waist.transform.SetParent(spine,true);return;
    }
   }
   foreach(Transform bone in b.GetComponentsInChildren<Transform>(true))if(bone.name=="Bricktron Spine"){waist.transform.SetParent(bone,true);break;}
  }
  else foreach(var leg in new[]{b.LeftFoot,b.RightFoot})if(leg!=null && leg.Limb){
    Transform foot=leg.Limb.transform;
    Vector3 pos=b.transform.InverseTransformPoint(foot.position);pos.y=.004f;
    GameObject shoe=MaceKit.Model(kind,b.transform,pos,Quaternion.identity,Vector3.one);
    shoe.transform.SetParent(foot,true);models.Add(shoe);
  }
 }
 void OnDestroy(){MaceKit.RestoreGear(hidden);Clear();}
}
public class MaceRack:MonoBehaviour {
 ToolRack rack;
 List<GameObject> models=new List<GameObject>();
 List<Renderer> hidden=new List<Renderer>();
 readonly List<MeshFilter> filters=new List<MeshFilter>();
 readonly int[] count=new int[3];
 int last=-1;bool dirty=true;
 public readonly bool[] wasSpecial=new bool[3],wasNormal=new bool[3];
 public void Mark(){dirty=true;}
 void OnEnable(){dirty=true;}
 static readonly float[] slots={-.556f,-.2f,.2f,.556f};
 void Awake(){rack=GetComponent<ToolRack>();}
 void OnDisable(){Clear();last=-1;}
 void Clear(){foreach(GameObject o in models)if(o){o.SetActive(false);Destroy(o);}models.Clear();MaceKit.RestoreGear(hidden);}
 void LateUpdate(){
  if(!dirty || !rack || !rack.recepteur)return;
  dirty=false;int a=0,b=0,c=0;
  foreach(var item in rack.recepteur.StoredItems){
   GameObject o=item.GameObject;if(!o)continue;MacePart p=o.GetComponent<MacePart>();
   if(p){if(p.kind==0)a++;if(p.kind==1)b++;if(p.kind==2)c++;}
  }
  int state=a+b*10+c*100;bool same=state==last;last=state;
  if(!same)Clear();
  else MaceKit.RestoreGear(hidden);
  if(state==0)return;
  count[0]=a;count[1]=b;count[2]=c;
  GetComponentsInChildren<MeshFilter>(false,filters);
  foreach(MeshFilter f in filters){
   if(!f.sharedMesh)continue;string n=f.sharedMesh.name;
   int k=n=="Sword"?0:n=="Shield"?1:n=="Helmet"?2:-1;
   if(k<0 || count[k]==0)continue;
   Renderer r=f.GetComponent<Renderer>();
   if(r && MaceKit.HideGear(r)){hidden.Add(r);count[k]--;if(hidden.Count==a+b+c)break;}
  }
  filters.Clear();
  if(same)return;
  if(c>0)models.Add(MaceKit.Model(3,transform,new Vector3(0,.865f,0),Quaternion.identity,Vector3.one));
  for(int i=0;i<4;i++){
   float x=slots[i];
   if(i<a)models.Add(MaceKit.Model(0,transform,new Vector3(x,1.816f,.263f),Quaternion.Euler(180,0,0),Vector3.one*.731f));
   if(i<b)models.Add(MaceKit.Model(1,transform,new Vector3(x,1.921f,-.254f),Quaternion.Euler(90,180,0),new Vector3(.36f,.42f,.9f)));
   if(i<c)foreach(int s in new[]{-1,1})models.Add(MaceKit.Model(2,transform,new Vector3(x+s*.09f,.865f,.051f),Quaternion.identity,new Vector3(.53f,.94f,.81f)));
  }
 }
}


public class MaceCarry:MonoBehaviour{
 readonly List<Renderer> hidden=new List<Renderer>();
 readonly List<GameObject> added=new List<GameObject>();
 public void Clear(){
  foreach(var o in added)if(o){o.SetActive(false);Destroy(o);}added.Clear();
  foreach(var r in hidden)if(r)r.enabled=true;hidden.Clear();
 }
 public void Show(int k){
  Vector3 center=Vector3.zero;Transform anchor=transform;
  foreach(Renderer r in GetComponentsInChildren<Renderer>(true)){
   if(!(r is MeshRenderer || r is SkinnedMeshRenderer)||r.name.StartsWith("MaceKit"))continue;
   var f=r.GetComponent<MeshFilter>();
   if(f && f.sharedMesh){anchor=f.transform;center=f.sharedMesh.bounds.center;}
   if(r.enabled){hidden.Add(r);r.enabled=false;}
  }
  if(k==0)added.Add(MaceKit.Model(0,anchor,center-Vector3.up*.12f,Quaternion.identity,Vector3.one*.91f));
  if(k==1)added.Add(MaceKit.Model(1,anchor,center,Quaternion.Euler(68,0,0),Vector3.one*.94f));
  if(k==2)foreach(int side in new[]{-1,1})added.Add(MaceKit.Model(2,anchor,center+new Vector3(.19f*side,-.17f,0),Quaternion.identity,Vector3.one*1.08f));
  Debug.Log("[MaceKit] carrying "+k);
 }
}
public class MacePreview:MonoBehaviour{
 GameObject overlay,source;
 readonly List<Renderer> hidden=new List<Renderer>();
 readonly List<Renderer> renderers=new List<Renderer>();
 static Material blue;
 static Mesh[] plans=new Mesh[3];
 int current=-1;
 bool finished;
 public void Clear(){
  if(overlay){overlay.SetActive(false);Destroy(overlay);overlay=null;}
  foreach(var r in hidden)if(r)r.enabled=true;
  hidden.Clear();renderers.Clear();source=null;current=-1;
 }
 void OnDisable(){Clear();}
 static void Project(GameObject model,int k){
  var renderer=model.GetComponent<MeshRenderer>();
  var filter=model.GetComponent<MeshFilter>();
  if(!plans[k]){
   var mesh=Instantiate(filter.sharedMesh);
   var vertices=mesh.vertices;
   var uv=new Vector2[vertices.Length];
   for(int i=0;i<uv.Length;i++){
    var v=vertices[i];uv[i]=new Vector2(17f*(v.x+.79f*v.y+.64f*v.z),0.5f);
   }
   mesh.uv=uv;mesh.name="MaceKit plan "+k;plans[k]=mesh;
  }
  if(!blue || !blue.mainTexture){
   blue=new Material(renderer.sharedMaterial);
   var stripe=new Texture2D(32,1,TextureFormat.RGBA32,true);
   stripe.wrapMode=TextureWrapMode.Repeat;
   for(int i=0;i<32;i++)stripe.SetPixel(i,0,i<5?new Color32(149,226,255,255):new Color32(31,140,231,255));
   stripe.Apply();blue.mainTexture=stripe;
  }
  filter.sharedMesh=plans[k];renderer.sharedMaterial=blue;
  renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
 }
 void Add(Vector3 local,Quaternion rotation,float scale){
  var o=MaceKit.Model(current,overlay.transform,local,rotation,Vector3.one*scale);
  if(!finished)Project(o,current);
 }
 void HideOriginal(){
  // ShowRecipe may re-enable or replace the same source's renderers.
  source.GetComponentsInChildren<Renderer>(true,renderers);
  for(int i=hidden.Count-1;i>=0;i--){
   var r=hidden[i];
   if(r && renderers.Contains(r))continue;
   if(r)r.enabled=true;
   hidden.RemoveAt(i);
  }
  foreach(var r in renderers){
   if(!r || !r.enabled || r.transform.IsChildOf(overlay.transform) || r.name.StartsWith("MaceKit"))continue;
   if(r is MeshRenderer || r is SkinnedMeshRenderer || r is SpriteRenderer){
    if(!hidden.Contains(r))hidden.Add(r);
    r.enabled=false;
   }
  }
  renderers.Clear();
 }
 public void Show(GameObject src,int k,bool ready){
  if(overlay && source==src && current==k && finished==ready){HideOriginal();return;}
  Clear();source=src;current=k;finished=ready;
  overlay=new GameObject("MaceKit Table");overlay.layer=src.layer;
  var t=overlay.transform;t.SetParent(transform,false);
  t.localPosition=new Vector3(-.055f,.803f,-.443f);
  t.SetParent(src.transform,true);
  if(k==0){
   // Rest the head and pommel on the work surface.
   Add(new Vector3(.055f,.149f,0),Quaternion.Euler(0,35,-85),.92f);
  }else if(k==1){
   Add(new Vector3(0,.088f,0),Quaternion.Euler(0,-18,0),1);
  }else{
   foreach(int side in new[]{-1,1})Add(new Vector3(.211f*side,0,0),Quaternion.Euler(0,side*7,0),1.16f);
  }
  HideOriginal();
  Debug.Log("[MaceKit] "+(ready?"finished ":"3D plan ")+k);
 }
}
