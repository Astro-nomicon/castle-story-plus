using Brix.Game.AI;
using Brix.Game.Components;
using Brix.Legacy;

public static class ForestCut
{
    public static HarvestProject OrderFor(Labor worker)
    {
        return worker.IsNullOrReleased() ? null : worker.Project as HarvestProject;
    }

    // Sample the order on the felling blow. The worker may move on to a
    // different project before the local network callback spawns the logs.
    public static bool SuppressStump(DamagedTree tree,int damage,HarvestProject order)
    {
        return !tree.IsNullOrReleased() && tree.Hp>0 && damage>=tree.Hp &&
            !order.IsNullOrReleased() && !ForestOrders.LeaveStumps(order);
    }
}
