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

    public static string Menu(string code, string path)
    {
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
