using System;
using System.Text.RegularExpressions;

public static class TutorialCleanup
{
    // The sandbox menu can outlive its tutorial tooltip. Keep the global
    // disconnect and both assignments even if there is no button left.
    public static string Menu(string code,string path)
    {
        if(!path.EndsWith("/LTD.lua",StringComparison.OrdinalIgnoreCase) &&
           !path.Equals("LTD.lua",StringComparison.OrdinalIgnoreCase))return code;
        return Regex.Replace(code,
            @"(?m)(^function DisconnectLTD\(\)\s+Hooks\.Disconnect\(hk_SlowUpdate, TutorialUpdate\)\s+)(Hooks\.Disconnect\(theTooltip\.hk_OnPressNext, NextTooltip\))(?=[ \t]*\r?$)",
            "$1if not IsNilOrReleased(theTooltip) then $2 end");
    }
}
