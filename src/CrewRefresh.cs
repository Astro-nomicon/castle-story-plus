using System;

public static class CrewRefresh
{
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
