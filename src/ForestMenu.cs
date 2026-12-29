using System;
using System.Collections.Generic;
using Brix.Engine.Nature;
using Brix.Game.AI;
using Brix.Game.Beacons;
using Brix.Legacy;
using Brix.Lua;
using Brix.UI.Icons;
using MoonSharp.Interpreter;
using UnityEngine;
using Button=Brix.Legacy.PieContenu.Bouton;

public static class ForestMenu
{
    static bool Russian {
        get {
            string code=I2.Loc.LocalizationManager.CurrentLanguageCode;
            return String.IsNullOrEmpty(code) ? Application.systemLanguage==SystemLanguage.Russian :
                code.StartsWith("ru",StringComparison.OrdinalIgnoreCase);
        }
    }

    public static DynValue CspNewForest(CallbackArguments args)
    {
        ForestOrders.BeginPlacement();
        return DynValue.Void;
    }
    public static DynValue CspPlacingForest(CallbackArguments args)
    {
        return DynValue.NewBoolean(ForestOrders.Placing);
    }
    public static DynValue CspIsForest(CallbackArguments args)
    {
        return DynValue.NewBoolean(ForestOrders.IsForest(args.AsComponent<HarvestProject>(0,"CspIsForest",false)));
    }
    public static DynValue CspForestEnabled(CallbackArguments args)
    {
        var project=args.AsComponent<HarvestProject>(0,"CspForestEnabled",false);
        return DynValue.NewBoolean(ForestOrders.IsForest(project) ?
            ForestOrders.Continuous(project) : ForestOrders.LeaveStumps(project));
    }
    static bool Cutting(HarvestProject project){return (project.AcceptedTypes&NatureType.tree)!=0;}
    static void Toggle(HarvestProject project)
    {
        if(project && (ForestOrders.IsForest(project) || Cutting(project)))ForestOrders.Toggle(project);
    }
    public static DynValue CspToggleForest(CallbackArguments args)
    {
        Toggle(args.AsComponent<HarvestProject>(0,"CspToggleForest",false));
        return DynValue.Void;
    }

    public static Sprite BeaconIcon(HarvestProject project)
    {
        return ForestOrders.IsForest(project)?IconKeys.UI_TreeBrush.Get64():null;
    }

    // The in-world marker and the worker badge read BeaconMeta directly.
    // Never edit that shared object, since lumber orders also use it.
    public static Sprite OrderIcon(Sprite original,Component source)
    {
        var worker=source as Labor;
        var order=worker ? worker.Project as HarvestProject : source.GetComponentInParent<HarvestProject>();
        var icon=BeaconIcon(order);
        return icon ? icon : original;
    }

    static HarvestProject ProjectAt(object target)
    {
        var go=target as GameObject;
        var component=target as Component;
        if(!go && component)go=component.gameObject;
        if(!go)return null;
        var project=go.GetComponentInParent<HarvestProject>();
        if(project)return project;
        var driver=go.GetComponentInParent<BeaconDriver>();
        if(driver)return driver.project as HarvestProject;
        var beacon=go.GetComponentInParent<Beacon>();
        if(beacon)return beacon.project as HarvestProject;
        var zone=go.GetComponentInParent<ZoneDeCoupe>();
        return zone?zone.project as HarvestProject:null;
    }

    public static void Wheel(PieContenu.Menu menu,Dictionary<string,Button> buttons,Button hole)
    {
        Button harvest,remove;
        buttons.TryGetValue("Harvest Task",out harvest);
        buttons.TryGetValue("DeleteProject",out remove);
        var list=menu.boutons;
        for(int i=0;i<list.Count;i++){
            var item=list[i];
            if(item==null || item==hole)continue;
            if(item==harvest){
                bool ru=Russian;
                var sprite=IconKeys.UI_TreeBrush.Get64();
                // icone is a separate raw texture layer. Only sprite knows
                // which part of the shared UI atlas contains the tree.
                list.Insert(i+1,new Button{nom="CSP_Forest",size=item.size,color=item.color,
                    sprite=sprite,check=item.check,
                    titre=ru?"Посадка леса":"Plant forest",
                    tooltip=ru?"Выберите участок для бесплатной посадки":"Choose an area to plant for free",
                    accept=delegate{ForestOrders.BeginPlacement();}});
                return;
            }
            if(item!=remove)continue;
            var project=ProjectAt(menu.objet);
            if(!project)return;
            bool forest=ForestOrders.IsForest(project);
            if(!forest && !Cutting(project))return;
            bool enabled=forest?ForestOrders.Continuous(project):ForestOrders.LeaveStumps(project);
            bool russian=Russian;
            var icon=(forest?IconKeys._Pine_Tree:IconKeys._Log).Get64();
            var toggle=new Button{nom="CSP_ForestMode",size=42,color=enabled?Color.white:Color.gray,
                sprite=icon,accept=delegate{Toggle(project);}};
            if(forest){
                toggle.titre=enabled?(russian?"Непрерывно":"Continuous"):(russian?"Однократно":"Once");
                toggle.tooltip=enabled?(russian?"Перейти к разовой посадке":"Switch to planting once"):
                    (russian?"Засаживать участок снова после рубки":"Replant after trees are cut");
            }else{
                toggle.titre=russian?"Оставлять пни":"Leave stumps";
                toggle.tooltip=enabled?(russian?"Включено · нажмите для отключения":"On · click to disable"):
                    (russian?"Выключено · нажмите для включения":"Off · click to enable");
            }
            for(int j=i+1;j<list.Count;j++)if(list[j]==hole){list[j]=toggle;return;}
            list.Add(toggle);
            return;
        }
    }

    public static string Menu(string code,string path)
    {
        if(path.EndsWith("LUI/Menus/GameMenu.lua",StringComparison.OrdinalIgnoreCase))
            return GameMenu(code,Russian);
        if(path.EndsWith("LUI/Menus/Game/Menu_TaskList.lua",StringComparison.OrdinalIgnoreCase))
            return TaskList(code,Russian);
        if(path.EndsWith("LUI/Data/Data_Article.lua",StringComparison.OrdinalIgnoreCase))
            return Tooltips(code,Russian);
        return code;
    }

    static string TaskList(string code,bool ru)
    {
        if(code.Contains("CspIsForest"))return code;
        return code.Replace("return Data.Project:GetName(project.type)",
                "if project.type == fy_HarvestProject and project:CspIsForest() then return '"+
                (ru?"Посадка леса":"Plant forest")+"' end\n\t\treturn Data.Project:GetName(project.type)")
            .Replace("return Data.Project:GetHarvestIcon(project)",
                "if project:CspIsForest() then return IconKeys.UI_TreeBrush:Get64() end\n\t\treturn Data.Project:GetHarvestIcon(project)")
            .Replace("return Data.Project:GetHarvestIconColor(Data.Project:GetHarvestIcon(project))",
                "if project:CspIsForest() then return White end\n\t\treturn Data.Project:GetHarvestIconColor(Data.Project:GetHarvestIcon(project))");
    }

    // Add tooltips to the same bucket as the stock task buttons. No extra
    // files are required in Info/Lua and existing Harvest help stays intact.
    static string Tooltips(string code,bool ru)
    {
        const string load="self:_LoadAt(folderPath, \"Tooltip\", coroutine)";
        if(code.Contains("CspForestTips"))return code;
        string entries=ru?
            @"tip('Once', 'Однократно. Засадить свободные места один раз.')
              tip('Repeat', 'Непрерывно. Снова высаживать деревья после рубки.')
              tip('Stumps', 'Оставлять пни. Выключите, чтобы при рубке не оставались пни.')":
            @"tip('Once', 'Once. Plant the available space once.')
              tip('Repeat', 'Continuous. Replant after trees are cut.')
              tip('Stumps', 'Leave stumps. Disable to cut trees without leaving stumps.')";
        return code.Replace(load,load+@"
        self.CspForestTips = {}
        local function tip(key, text)
            local function build() return {{type='MiniLabel', Text=function() return text end}} end
            self.CspForestTips[key] = build
            self.Path[build] = {'CspForestTips', key}
            self.Tooltip._toFilepath[build] = 'CspForestTips_' .. key
            table.insert(self.Tooltip, build)
        end
        "+entries+"\n");
    }

    static string GameMenu(string code,bool ru)
    {
        if(code.Contains("CspNewForest"))return code;
        const string start="----harvest.options.boulder";
        const string after="_m.mh.harvestPlant = h";
        const string create="---harvest::cleanup";
        const string keys="_m.OnActionSelectedTask =\n\tfunction(v)";
        string normalized=code.Replace("\r\n","\n");
        int first=normalized.IndexOf(start,StringComparison.Ordinal);
        int last=normalized.IndexOf(after,StringComparison.Ordinal);
        if(first<0 || last<first || !normalized.Contains(create) || !normalized.Contains(keys))return code;
        string title=ru?"Посадка леса":"Plant forest";
        string helpers=@"
_m.CspForestSelected = function()
    return Data.Project:IsSelectedOfTypeHarvest() and Data.Project:GetSelected():CspIsForest()
end
_m.CspHarvestSelected = function()
    return Data.Project:IsSelectedOfTypeHarvest() and not Data.Project:GetSelected():CspIsForest()
end
";
        string controls=@"
do
local function option(name, key, icon, slot, label, caption, mode)
    local h = MenuHandle.New()
    h.Visible = function()
        if mode == nil then
            return _m.CspHarvestSelected() and Data.Project:GetSelected():GetNatureTypeFlag(NatureType.tree)
        end
        return _m.CspForestSelected()
    end
    h.Icon = function() return icon:Get64() end
    h.IconColor = function() return White end
    h.IconSize = function() return 40 end
    h.TextColor = function() return CastleYellow end
    h.Label = function() return label end
    h.Count = function() return caption end
    h.hasHotkey = true
    h.HotkeyLabel_Text = function() return UIGame.GetKeyBindingCodename('Projects','project_TaskActionSlot' .. slot) end
    h.TooltipPath = function() return {'CspForestTips', key} end
    h.Highlight = function()
        if h.Visible() and Data.Project:GetSelected():CspForestEnabled() == (mode ~= false) then return HighlightMode.All end
        return HighlightMode.None
    end
    h.OnAction = function()
        if UIGame.IsPaused() or not h.Visible() then return end
        local p = Data.Project:GetSelected()
        if mode == nil or p:CspForestEnabled() ~= mode then
            p:CspToggleForest()
            _m.sh.harvest.ev_refresh:Invoke()
        end
    end
    h.ev_refresh = Event.New()
    h.onRefreshHighlight = Event.New()
    _m.onSetPickerOptions:AddListener(function() h.ev_refresh:Invoke() end)
    _m.onSetSelectedProject:AddListener(function() h.ev_refresh:Invoke() end)
    _m.sh.harvest.ev_onLoad:AddListener(function(m, sh) m.AddMenuHandleToggle(h, sh) end)
    _m.mg.projectContext:AddChild(h)
    _m.mh[name] = h
end
"+(ru?@"
option('plantOnce', 'Once', IconKeys._Pine_Tree, 1, 'Однократно', 'Разово', false)
option('replant', 'Repeat', IconKeys.UI_TreeBrush, 2, 'Непрерывно', 'Повтор', true)
option('leaveStumps', 'Stumps', IconKeys._Log, 6, 'Оставлять пни', 'Пни', nil)":@"
option('plantOnce', 'Once', IconKeys._Pine_Tree, 1, 'Once', 'Once', false)
option('replant', 'Repeat', IconKeys.UI_TreeBrush, 2, 'Continuous', 'Repeat', true)
option('leaveStumps', 'Stumps', IconKeys._Log, 6, 'Leave stumps', 'Stumps', nil)")+@"
end
";
        string placement=@"
do
local h = MenuHandle.New()
h.Icon = function() return IconKeys.UI_TreeBrush:Get64() end
h.IconColor = function() return Project:ProjectUnderCap() and White or Gray end
h.IconSize = function() return 32 end
h.Label = function() return '"+title+@"' end
h.hasFgLabel = true
h.FrontImage_Width = function() return 64 end
h.FrontImage_Height = function() return 64 end
h.OnAction = function()
    if not UIGame.IsPaused() and Project:ProjectUnderCap() then UIGame.CspNewForest() end
end
h.Highlight = function() return UIGame.CspPlacingForest() and HighlightMode.Bottom or HighlightMode.None end
h.ev_refresh = Event.New()
h.onRefreshHighlight = Event.New()
_m.onSetPickerOptions:AddListener(function() h.onRefreshHighlight:Invoke() end)
_m.mg.newTask:AddChild(h)
_m.mh.newTask.onLoad:AddListener(function(m) m.AddMenuHandleToggle(h, _m.sh.newHarvestTask) end)
_m.mh.newTask.onOpen:AddListener(function() h.ev_refresh:Invoke() end)
_m.bh.newForest = h
end

";
        last=normalized.IndexOf('\n',normalized.IndexOf("\nend",last,StringComparison.Ordinal)+1);
        if(last<=first)return code;
        string options=normalized.Substring(first,last-first).Replace("Data.Project:IsSelectedOfTypeHarvest()","_m.CspHarvestSelected()");
        return (normalized.Substring(0,first)+helpers+options+controls+normalized.Substring(last))
            .Replace(create,placement+create)
            .Replace("h.LabelText = ||Data.Project:GetName(Data.Project:GetSelectedType())",
                "h.LabelText = ||_m.CspForestSelected() and '"+title+"' or Data.Project:GetName(Data.Project:GetSelectedType())")
            .Replace(keys,keys+@"
        if _m.CspForestSelected() then
            if v == 1 then _m.mh.plantOnce.OnAction() end
            if v == 2 then _m.mh.replant.OnAction() end
            return
        end
        if v == 6 and _m.mh.leaveStumps.Visible() then _m.mh.leaveStumps.OnAction() return end");
    }
}
