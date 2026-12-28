using System;
using System.Threading;
using Brix.Engine;
using Brix.Legacy;

public static class ObstacleSearch
{
    struct Entry
    {
        public long Version;
        public XYZ Cell;
        public bool Near;
    }

    // Per-thread slots retain only values, never a scene or a pooled unit.
    // Versions identify both the registry and its current tree membership.
    static long next;
    [ThreadStatic] static Entry[] slots;

    public static void Changed(ref long version)
    {
        Interlocked.Exchange(ref version,Interlocked.Increment(ref next));
    }

    public static bool Near(TreeRegistry trees,XYZ cell,ref long version)
    {
        long current=Interlocked.Read(ref version);
        if(current==0)return trees.IsNearATree(cell);
        var table=slots;
        if(table==null)slots=table=new Entry[1024];
        int index=unchecked((cell.x*73856093 ^ cell.y*19349663 ^ cell.z*83492791) & (table.Length-1));
        if(table[index].Version==current && table[index].Cell.x==cell.x &&
           table[index].Cell.y==cell.y && table[index].Cell.z==cell.z)
            return table[index].Near;

        bool near=trees.IsNearATree(cell);
        table[index].Cell=cell;
        table[index].Near=near;
        table[index].Version=current;
        return near;
    }
}
