using fyserver.Services;

namespace fyserver;

public static class Command
{
    private static readonly TextWriter OriginalOut = Console.Out;
    private static readonly TextWriter NullWriter = TextWriter.Null;

    /// <summary>
    /// 在后台线程启动控制台命令循环；进程生命周期由 host 控制，这里绝不阻塞停机。
    /// 非交互模式（无控制台/输入被重定向，如 systemd 服务）下不启动。
    /// </summary>
    public static void StartCommandLoop(UserStoreService users, StoreConfigService storeConfig, MatchManagerService matches, Action stop)
    {
        if (Console.IsInputRedirected)
        {
            Console.WriteLine("非交互模式：跳过命令循环");
            return;
        }

        new Thread(() =>
        {
            try { Run(users, storeConfig, matches, stop); }
            catch (Exception ex)
            {
                Console.SetOut(OriginalOut);
                Console.WriteLine($"命令循环已退出：{ex.Message}");
            }
        })
        { IsBackground = true, Name = "console-commands" }.Start();
    }

    private static void Run(UserStoreService users, StoreConfigService storeConfig, MatchManagerService matches, Action stop)
    {
        Console.WriteLine("服务器已完整启动，按下C进入命令模式");

        while (true)
        {
            if (Console.ReadKey().Key == ConsoleKey.C)
            {
                while (true)
                {
                    TempWriteLine("\n请输入命令：");
                    string command = Console.ReadLine()?.Trim().ToLower() ?? "";
                    try
                    {
                        switch (command)
                        {
                            case "reloadstore":
                                storeConfig.Reload();
                                TempWriteLine("商店配置已重新加载。");
                                break;
                            case "cm":
                                matches.MatchedPairs.Clear();
                                TempWriteLine("清空。");
                                break;
                            case "savedbfo":
                                users.RecordIncremental();
                                TempWriteLine("已增量保存。");
                                break;
                            case "savedbss":
                                users.RecordFull();
                                TempWriteLine("已全量保存。");
                                break;
                            case "clearusers":
                                users.ClearAll();
                                TempWriteLine("所有用户数据已清除。");
                                break;
                            case "help":
                                TempWriteLine("可用命令：reloadstore, cm, clearusers, help, savedbfo, savedbss, exit, exitall");
                                break;
                            case "exitall":
                                TempWriteLine("行");
                                Console.SetOut(OriginalOut);
                                stop();
                                return;
                            case "exit":
                                TempWriteLine("行");
                                goto resume;
                            default:
                                TempWriteLine("未知命令。输入 'help' 获取可用命令列表。");
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        TempWriteLine($"命令执行失败：{ex.Message}");
                    }
                }
            resume:
                Console.SetOut(OriginalOut);
            }
        }
    }

    public static void TempWriteLine(string message)
    {
        Console.SetOut(OriginalOut);
        Console.WriteLine(message);
        Console.SetOut(NullWriter);
    }
}
