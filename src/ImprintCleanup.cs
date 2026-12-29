using Brix.External.Factories;
using UnityEngine;

public static class ImprintCleanup
{
    // Exit from the UI destroys all scenes before OnApplicationQuit.
    // The registry's own destroy signal fires before BrixSingleton clears
    // Instance. Normal map changes never need a listener.
    public static void Watch()
    {
        var registry=MainGameObjectRegistry.Instance;
        if(!registry || !registry.Initialized)return;
        registry.OnDestroySignal.ConnectOnce<MainGameObjectRegistry>(Release,registry);
    }

    static void Release(MainGameObjectRegistry registry)
    {
        if(!ReferenceEquals(registry,MainGameObjectRegistry.Instance))return;
        // Include inactive objects: Unity can already have disabled them.
        // Ignore assets, duplicate IDs and objects owned by another registry.
        foreach(var imprint in Resources.FindObjectsOfTypeAll<FactorylessImprint>()){
            if(!imprint || !imprint.Registered || string.IsNullOrEmpty(imprint.Id))continue;
            if(registry.Find(imprint.Id)!=imprint.gameObject)continue;
            if(registry.Unregister(imprint.Id))imprint.Registered=false;
        }
    }
}
