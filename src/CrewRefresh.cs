using System;

public static class CrewRefresh
{
    // The existing title only refreshes on project events and hover. Changing
    // faction policy need not change crew membership (e.g. on a new map).
    // Reuse the menu's existing update signal and refresh only that one title.
    const string TaskTitle = @"
local cspTitleFrames, cspLastTitle = 0, nil
local function cspRefreshTasks()
    _m._collapsed:InvokeAll()
    cspTitleFrames = cspTitleFrames - 1
    if cspTitleFrames > 0 then return end
    cspTitleFrames = 15
    local title = GetLocalized(""##task_idle"")
    if title == cspLastTitle then return end
    cspLastTitle = title
    _RefreshTitleForProject(Data.Project.idleId)
end
";

    // Both the loop and the visibility bindings ask HasCrewMember about each
    // slot. The two combat totals each walk the faction's entire creation map.
    const string Wrapper = @"
_p.RefreshAll = function(self)
    local panel = self._t
    local count
    if panel:IsKnightProject() then
        count = panel.data.GetTotalMeleeCount()
    elseif panel:IsArcherProject() then
        count = panel.data.GetTotalRangedCount()
    else
        return cspRefreshCrew(self)
    end
    local previous = panel._cspCrewSize
    panel._cspCrewSize = count
    local ok, result = pcall(cspRefreshCrew, self)
    panel._cspCrewSize = previous
    if not ok then error(result) end
    return result
end

";

    // The stock task bar reads only lengths. Cache the lengths on the usual
    // project events, and materialize an actual roster only on explicit access.
    static string Counts(string code)
    {
        const string idle="self._getIdlersInfo = Project.GetIdlersInfo()";
        const string busy="self._getBuildersInfo[project] = Project.GetBuildersInfo(project)";
        const string clear="self._getBuildersInfo[project] = nil";
        const string readIdle="return self._getIdlersInfo";
        const string readBusy="return self._getBuildersInfo[project]";
        if(code.Contains("__csp_crew_count") || !code.Contains(idle) || !code.Contains(busy) ||
           !code.Contains(clear) || !code.Contains(readIdle) || !code.Contains(readBusy))return code;
        const string idlers="return #self:GetIdlersInfo().";
        const string builders="return #self:GetBuildersInfo(project).";
        if(!code.Contains(idlers+"all") || !code.Contains(idlers+"busy") || !code.Contains(idlers+"selected") ||
           !code.Contains(builders+"all") || !code.Contains(builders+"selected"))return code;
        return code.Replace(clear,clear+"\n        if self._cspBuilders then self._cspBuilders[project] = nil end")
            .Replace(idle,@"self._getIdlersInfo = nil
        self._cspIdle = Project.GetIdlersInfo(""__csp_crew_count"")")
            .Replace(busy,@"self._getBuildersInfo[project] = nil
        self._cspBuilders = self._cspBuilders or {}
        self._cspBuilders[project] = Project.GetBuildersInfo(project, ""__csp_crew_count"")")
            .Replace(readIdle,@"if self._cspIdle and not self._getIdlersInfo then
            self._getIdlersInfo = Project.GetIdlersInfo()
        end
        return self._getIdlersInfo")
            .Replace(readBusy,@"if self._cspBuilders and self._cspBuilders[project] and not self._getBuildersInfo[project] then
            self._getBuildersInfo[project] = Project.GetBuildersInfo(project)
        end
        return self._getBuildersInfo[project]")
            .Replace(idlers,"return self._cspIdle.")
            .Replace(builders,"return self._cspBuilders[project].");
    }

    public static string Menu(string code, string path)
    {
        if (path.EndsWith("/LUI/Data/Data_Project.lua",StringComparison.OrdinalIgnoreCase))return Counts(code);
        if (path.EndsWith("/LUI/Menus/Game/Menu_TaskList.lua", StringComparison.OrdinalIgnoreCase)) {
            const string update = "_m.ConnectWhen(hk_Update,";
            const string callback = "||_m._collapsed:InvokeAll()";
            int at = code.IndexOf(update, StringComparison.Ordinal);
            if (at < 0 || !code.Contains(callback) || !code.Contains("local _RefreshTitleForProject =")) return code;
            return code.Insert(at, TaskTitle).Replace(callback,"cspRefreshTasks");
        }
        if (!path.EndsWith("/LUI/Panels/TaskbarProjectCrewPanel.lua", StringComparison.OrdinalIgnoreCase))
            return code;
        const string melee = "return id <= self.data.GetTotalMeleeCount()";
        const string ranged = "return id <= self.data.GetTotalRangedCount()";
        const string refresh = "_p.RefreshAll =";
        const string next = "---root: refresh hover panels";
        int start = code.IndexOf(refresh, StringComparison.Ordinal);
        if (start < 0 || !code.Contains(melee) || !code.Contains(ranged)) return code;
        int end = code.IndexOf(next, start, StringComparison.Ordinal);
        if (end < 0) return code;
        return code.Insert(end, Wrapper).Remove(start, refresh.Length).Insert(start, "local cspRefreshCrew =")
            .Replace(melee, "return id <= (self._cspCrewSize or self.data.GetTotalMeleeCount())")
            .Replace(ranged, "return id <= (self._cspCrewSize or self.data.GetTotalRangedCount())");
    }
}
