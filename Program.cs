using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;


namespace EbstoreAgent
{
    class Program
    {
        static void Main(string[] args)
        {
            try
            { 
                //Set configuration number
                if (args.Length > 0)
                {
                    if (args.Length == 1)
                    {
                        if (Utilities.GetStringValue(args[0]).Contains(".json"))
                        {
                            Settings.ConfigurationFilename = Utilities.GetStringValue(args[0]);
                        }

                    }
                    else if (args.Length == 2)
                    {
                        if (Utilities.GetStringValue(args[1]).Contains(".json"))
                        {
                            Settings.ConfigurationFilename = Utilities.GetStringValue(args[1]);
                        }
                    }
                }

                Settings.Init();

                AgentLogger.LogInfo("program-start");

                //Init DB
                if (File.Exists(Settings.SqlLitePath) == false)
                {
                    using (DataAccess da = new DataAccess(OpenConnection: false))
                    {
                        //Settings.DataAccess.CreateDatabase(); //jeff - code change
                        da.CreateDatabase();
                    }
                }
                Settings.InitDb();
                Settings.DataAccess.SetPragmas();
                Settings.StartTime = DateTime.Now;

                //Begin logging
                Settings.LogFile = null;
                Settings.LogFile = Path.Combine(Settings.LogPath, "EbstoreAgent_" + DateTime.Now.ToFileTime() + ".log");
                Console.WriteLine("MachineId: " + Settings.MachineId);

                //Clear temp folder if requested
                if (Settings.ClearTempAtStartup)
                {
                    Utilities.DeleteFiles(Settings.TempPath);
                    AgentLogger.LogInfo("temp-folder-cleared");
                }

                //Act on CLI arguments
                if (args.Length > 0)
                {
                    Console.WriteLine("\r\nCommand: " + args[0].ToUpper());
                    AgentLogger.LogCommand(args[0].ToUpper());

                    //CONNECT
                    if (args[0].ToUpper() == "CONNECT")
                    {
                        Console.WriteLine("\r\nConnecting...");
                        //AgentLogger.LogInfo("connecting");

                        using (Connect c = new Connect())
                        {
                            // Logged downstream
                            c.Execute().Wait();
                        }
                    }

                    //Delete and rebuild inventory list with hashes
                    else if (args[0].ToUpper() == "REPO-REBUILD")
                    {
                        Console.WriteLine("\r\nDo you wish to WIPE AND REBUILD the local file database? This can take HOURS! (y/N)");
                        string rebuildConfirmation = Console.ReadLine();
                        Console.WriteLine("\r\nDo you wish to sync the local db to the server? (Y/n)");
                        string resyncConfirmation = Console.ReadLine();

                        AgentLogger.LogCommand("REPO-REBUILD", "Wipe+Rebuild local db:" + rebuildConfirmation + " | Sync local db to server: " + resyncConfirmation);

                        //Perform scan
                        if (rebuildConfirmation.ToLower() == "y")
                        {
                            AgentLogger.LogInfo("reporebuild-start");
                            using (Inventory inventory = new Inventory())
                            {
                                inventory.Rebuild().Wait();
                            }
                            AgentLogger.LogInfo("reporebuild-complete");
                        }

                        //Sync DB with server
                        if (resyncConfirmation.ToLower() == "y")
                        {
                            AgentLogger.LogInfo("reporesync-start");
                            using (Inventory inventory = new Inventory())
                            {
                                inventory.Sync().Wait();
                            }
                            AgentLogger.LogInfo("reporesync-complete");
                        }
                    }

                    //Detect changes and update inventory 
                    else if (args[0].ToUpper() == "REPO-RESCAN")
                    {
                        Console.WriteLine("\r\nDo you wish to scan both the file system and the database for changes? This is faster than a full rebuild (y/N)");
                        string c = Console.ReadLine();
                        if (c.ToLower() == "y")
                        {
                            AgentLogger.LogCommand(args[0].ToUpper(), "scan both the file system and the database for changes: " + c.ToLower());
                            //Perform rescan
                            using (Inventory inventory = new Inventory())
                            {
                                inventory.Rescan(false).Wait();
                            }
                        }
                    }

                    //Quick REFRESH
                    else if (args[0].ToUpper() == "REPO-QUICK-REFRESH")
                    {
                        Console.WriteLine("\r\nSearching for new files in paths marked as dynamic, and refreshing database.");
                        AgentLogger.LogCommand(args[0].ToUpper());

                        //Perform quick refresh
                        using (Inventory inventory = new Inventory())
                        {
                            inventory.Rescan(true).Wait();
                        }
                    }
                    
                    //Resync inventory with broker
                    else if (args[0].ToUpper() == "REPO-SYNC")
                    {
                        AgentLogger.LogCommand(args[0].ToUpper());
                        using (Inventory inventory = new Inventory())
                        {
                            inventory.Sync().Wait();
                        }
                    }

                    //Process INTAKE DELETE folders
                    else if (args[0].ToUpper() == "REPO-INTAKE")
                    {
                        using (RepoSync c = new RepoSync())
                        {
                            c.Delete().Wait();
                            c.Intake().Wait();
                        }
                    }

                    //DERIVE
                    else if (args[0].ToUpper() == "REPO-DERIVE")
                    {
                        Console.WriteLine("\r\nProcessing missing derivatives...");
                        using (Derive c = new Derive())
                        {
                            AgentLogger.LogCommand(args[0].ToUpper());
                            c.Execute().Wait();
                        }
                    }

                    //Process FILE SYNC
                    else if (args[0].ToUpper() == "FILE-SYNC")
                    {
                        Console.WriteLine("\r\nProcessing file sync maps...");
                        using (Sync c = new Sync())
                        {
                            c.Execute().Wait();
                        }
                    }

                    //Process FILE INVENTORY
                    else if (args[0].ToUpper() == "FILE-INVENTORY")
                    {
                        Console.WriteLine("\r\nInventory storage units");
                        using (Sync c = new Sync())
                        {
                            c.PerformInventory().Wait();
                        }
                    }

                    //HELP
                    else
                    {
                        ShowHelp();
                    }

                }
                else
                {
                    ShowHelp();
                }

                //Write out elapsed time
                Console.WriteLine("Elapsed Time: " + (DateTime.Now - Settings.StartTime).TotalMilliseconds);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[ERROR] Fatal Error. {0} | {1}", ex.Message, ex.StackTrace);
                AgentLogger.LogError("program-end", "Fatal Error. " + ex.Message, 1, ex.StackTrace);
            }
            finally
            {
                if (Settings.DataAccess != null) Settings.DataAccess.Dispose();
            }

        }

        private static void ShowHelp()
        {
            Console.WriteLine("");
            Console.WriteLine("EbstoreAgent [COMMAND] [CONFIG_ID]\r\n");
            Console.WriteLine(@"
Commands:
    CONNECT
    REPO-RESCAN
    REPO-REBUILD
    REPO-QUICK-REFRESH
    REPO-SYNC
    REPO-INTAKE
    REPO-DERIVE
    FILE-SYNC
    FILE-INVENTORY
");
            Console.WriteLine("");
        }        
    }
}
