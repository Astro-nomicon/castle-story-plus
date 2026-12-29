using System;
using System.Collections.Generic;
using Brix.Engine;
using Brix.Game.AI;
using Motus.Behavior;
using UnityEngine;

// Only player-grown trees have a growth record. Map trees can be equally
// small and must stay harvestable, regardless of their native size bits.
public static class ForestGuard
{
    static readonly Predicate<XYZ> young=ForestGrowth.IsYoung;
    static readonly Func<XYZ,bool> protectedRoot=ForestGrowth.IsYoung;

    public static void Filter(HashSet<XYZ> trees)
    {
        if(trees.Count!=0)trees.RemoveWhere(young);
    }

    public static bool YoungAt(Vector3 position)
    {
        return ForestGrowth.IsYoung(XYZ.FromVector3(position));
    }

    public static void Watch(WorkNodeGenerator<TreeGoal> cutting)
    {
        cutting.WorkInvalidCondition=Invalid;
        cutting.ActionWrappers.Add(GuardAxe);
    }

    static bool Invalid(TreeGoal goal,Labor worker)
    {
        return ForestGrowth.IsYoung(goal.voxel.position);
    }

    // Both an area job and a queued direct order can outlive the original
    // tree. End the axe loop if a sapling took its place during the walk or
    // swing. The generator still runs its normal end and pool cleanup.
    static Node GuardAxe(Node action,TreeGoal goal,Labor worker)
    {
        return Node.ConditionNode(action,true).Condition(protectedRoot,goal.voxel.position);
    }
}
