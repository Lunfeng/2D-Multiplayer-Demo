using Fantasy;
using System;
using UnityEngine;

public class Singleton<T> where T : Singleton<T>
{
    private static T instance;
    public static T Instance
    {
        get
        {
            if (instance == null)
            {
                instance = (T)Activator.CreateInstance(typeof(T));
            }
            return instance;
        }
    }
}

public class SingletonMono<T> : MonoBehaviour where T : SingletonMono<T>
{
    private static T instance;
    public static T Instance => instance;

    /// <summary>注册当前组件为单例并初始化，销毁重复实例。</summary>
    protected void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this as T;
        instance.Init();
    }

    /// <summary>销毁当前单例时清除静态实例引用。</summary>
    protected virtual void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    /// <summary>提供单例注册完成后的初始化入口，由派生组件按需实现。</summary>
    protected virtual void Init()
    {

    }
}
