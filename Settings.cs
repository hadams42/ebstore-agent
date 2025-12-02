using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.PlatformAbstractions;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Data.SQLite;

namespace EbstoreAgent
{
    public static class Settings
    {
        public static string LogFile = null;
        public static string UploadQueueUrlTemplate = null;
        public static string DownloadQueueUrlTemplate = null;
        public static string DeleteFileUrlTemplate = null;
        public static string DownloadStripeUrlTemplate = null;
        public static string DerivativeUrlTemplate = null;
        public static string ReservationUrlTemplate = null;
        public static string UploadUrlTemplate = null;
        public static string SyncBatchUrlTemplate = null;
        public static string SyncPrepUrlTemplate = null;
        public static string SyncFinalizeUrlTemplate = null;
        public static string SyncFinalizePartialUrlTemplate = null;
        public static string CreateDownloadUrlTemplate = null;
        public static long BytesTransfered = 0;
        public static DateTime StartTime;
        public enum VersioningModes { Replace, Version, None }
        private static IConfiguration _Configuration { get; set; }
        private static Dictionary<string, string> _Paths { get; set; }

        public static StorageList Storage { get; private set; }
        public static MapList FileMaps { get; private set; }
        public static MapList RepoMaps { get; private set; }
        public static MapList InventoryMaps { get; private set; }
        public static FilterList Filters { get; private set; }

        public static DataAccess DataAccess;

        public static int MaxRuntimeMinutes
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "max_runtime_minutes"), 0);
            }
        }

        public static int StripeSize
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "stripe_size"), 10000);
            }
        }

        public static int MinimumFreeGb
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "minimum_free_gb"), 2);
            }
        }

        public static int AutoRefreshInterval
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "auto_refresh_interval"), 3600);
            }
        }

        public static int SyncBatchSize
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "sync_batch_size"), 1000);
            }
        }

        public static int RequestTimeout
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "request_timeout"), 120);
            }
        }

        public static int DownloadBatchSize
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "download_batch_size"), 50);
            }
        }

        public static int UploadToDownloadRatio
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "upload_to_download_ratio"), 60);
            }
        }

        public static string ScriptPath
        {
            get
            {
                return Utilities.GetWindowsPath(Setting("settings", "script_path"));
            }
        }

        public static string ManifestsPath
        {
            get
            {
                return Utilities.GetWindowsPath(Setting("settings", "manifests_path"));
            }
        }

        private static string _SkipLogPath = null;
        public static string SkipLogPath
        {
            get
            {
                if (_SkipLogPath == null)
                {
                    string filename = "skip_log." + DateTime.Now.ToString("yyyyMMddHHmmss") + ".txt";
                    _SkipLogPath = Path.Combine(LogPath, filename);
                }

                return _SkipLogPath;
            }
        }

        public static string PythonExecutablePath
        {
            get
            {
                return Utilities.GetWindowsPath(Setting("settings", "python_executable_path"));
            }
        }

        public static string TempPath
        {
            get
            {
                return Utilities.GetWindowsPath(Setting("settings", "temp_path"));
            }
        }

        public static string S3ProxyHost
        {
            get
            {
                return Utilities.GetStringValue(Setting("settings", "s3_proxy_host"));
            }
        }

        public static int S3ProxyPort
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "s3_proxy_port"), 0);
            }
        }

        public static double MaxFileSize
        {
            get
            {
                return Utilities.GetDoubleValue(Setting("settings", "max_file_size"));
            }
        }

        public static double BandwidthThrottleMbs
        {
            get
            {
                return Utilities.GetDoubleValue(Setting("settings", "bandwidth_throttle_mbs"));
            }
        }

        public static long S3ChunkSize
        {
            get
            {
                return Utilities.GetLongValue(Setting("settings", "s3_chunk_size"));
            }
        }

        public static int MaxParallelism
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "max_parallelism"), 1);
            }
        }

        public static bool ClearTempAtStartup
        {
            get
            {
                return Utilities.GetBoolValue(Setting("settings", "clear_temp_at_startup"));
            }
        }

        public static bool IgnoreDelete
        {
            get
            {
                return Utilities.GetBoolValue(Setting("settings", "ignore_delete"));
            }
        }

        public static bool WhatIf
        {
            get
            {
                return Utilities.GetBoolValue(Setting("settings", "what_if"));
            }
        }

        public static string SqlLitePath
        {
            get
            {
                return Utilities.GetWindowsPath(Setting("settings", "sql_lite_path"));
            }
        }

        public static string LogPath
        {
            get
            {
                return Utilities.GetWindowsPath(Setting("settings", "log_path"));
            }
        }

        public static string MachineId
        {
            get
            {
                return Utilities.GetStringValue(Setting("settings", "machine_id"));
            }
        }

        public static string AgentKey
        {
            get
            {
                return Utilities.GetStringValue(Setting("settings", "agent_key"));
            }
        }

        public static int PingInterval
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "ping_interval"));
            }
        }
        public static int RestartInterval
        {
            get
            {
                return Utilities.GetIntValue(Setting("settings", "restart_interval"));
            }
        }
        public static string SharedSecret
        {
            get
            {
                return Utilities.GetStringValue(Setting("Settings", "shared_secret"));
            }
        }

        public static string ServerUrl
        {
            get
            {
                return Utilities.GetStringValue(Setting("Settings", "server_url"));
            }
        }

        public static bool EncryptFileTransfer
        {
            get
            {
                return Utilities.GetBoolValue(Setting("Settings", "encrypt_file_transfer"));
            }
        }




        public static string ConfigurationFilename { get; set; }

        //-----------------------------------------------------------------------------------
        static Settings()
        {
          
        }

        //-----------------------------------------------------------------------------------
        public static void Init()
        {
            try
            {
                //Read configuration file
                var env = PlatformServices.Default.Application;

                if (ConfigurationFilename == null)
                {
                    Console.WriteLine("Enter configuration filename: ");
                    ConfigurationFilename = Console.ReadLine().Trim();
                }

                _Configuration = new ConfigurationBuilder()
                    .AddJsonFile(Path.Combine(env.ApplicationBasePath, ConfigurationFilename))
                    .Build();

                //Read in filter list (must be read before reading in maps)
                Filters = new FilterList(SettingDictionaryList("filters"));
                if (Filters == null)
                {
                    throw new Exception("[ERROR] Missing 'filters' section in config.json.");
                }

                //Read in storage
                Storage = new StorageList(SettingDictionaryList("storage"));
                
                //Read in maps
                FileMaps = new MapList(SettingDictionaryList("file_maps"), MapType.File);
                RepoMaps = new MapList(SettingDictionaryList("repo_maps"), MapType.Repo);
                InventoryMaps = new MapList(SettingDictionaryList("inventory_maps"), MapType.Inventory);


                //Read in path settings
                Settings.DownloadQueueUrlTemplate = Settings.ServerUrl + "/queue/get-download/" + Settings.MachineId + "/" + Settings.DownloadBatchSize.ToString();
                Settings.DownloadStripeUrlTemplate = Settings.ServerUrl + "/stripe/download/{hash}/" + Settings.MachineId + "/{stripe}";
                Settings.CreateDownloadUrlTemplate = Settings.ServerUrl + "/queue/create-download/" + Settings.MachineId;
                Settings.UploadQueueUrlTemplate = Settings.ServerUrl + "/queue/get-upload/" + Settings.MachineId;
                Settings.ReservationUrlTemplate = Settings.ServerUrl + "/stripe/reserve/{hash}/" + Settings.MachineId + "/{stripe}";
                Settings.UploadUrlTemplate = Settings.ServerUrl + "/stripe/upload/{hash}/" + Settings.MachineId + "/{reservation}/{stripe}/{stripeCount}";
                Settings.DerivativeUrlTemplate = Settings.ServerUrl + "/queue/get-derivative/" + Settings.MachineId;
                Settings.SyncBatchUrlTemplate = Settings.ServerUrl + "/sync/batch/" + Settings.MachineId;
                Settings.SyncPrepUrlTemplate = Settings.ServerUrl + "/sync/prep/" + Settings.MachineId;
                Settings.SyncFinalizeUrlTemplate = Settings.ServerUrl + "/sync/finalize/" + Settings.MachineId;
                Settings.SyncFinalizePartialUrlTemplate = Settings.ServerUrl + "/sync/finalize-partial/" + Settings.MachineId;
                Settings.DeleteFileUrlTemplate = Settings.ServerUrl + "/queue/delete-file/{hash}/" + Settings.MachineId;
            }
            catch (Exception ex)
            {
                throw new Exception("[ERROR] Cannot initialize settings. " + ex.Message + " | " + ex.StackTrace , ex);
            }
        }

        //-----------------------------------------------------------------------------------
        public static void InitDb()
        {
            Settings.DataAccess = new DataAccess();

        }

        //-----------------------------------------------------------------------------------
        public static string Setting(string Section, string Key)
        {
            try
            {
                return _Configuration.GetSection("configuration").GetSection(Section)[Key];
            }
            catch
            {
                return "";
            }
        }

        //-----------------------------------------------------------------------------------
        public static List<string> SettingStringList(string Section)
        {
            List<string> list = new List<string>();

            try
            {
                var children = _Configuration.GetSection("configuration").GetSection(Section).GetChildren(); //[Key];
                foreach (ConfigurationSection child in children)
                {
                    list.Add(child.Value);
                }
                return list;
            }
            catch
            {
                return list;
            }
        }

        //-----------------------------------------------------------------------------------
        //Returns configuration objects, not value. Use .value to return value
        public static List<Dictionary<string, object>> SettingDictionaryList(string Section)
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();

            try
            {
                var children = _Configuration.GetSection("configuration").GetSection(Section).GetChildren(); //[Key];
                foreach (ConfigurationSection child in children)
                {
                    var grandChildren = child.GetChildren();
                    Dictionary<string, object> item = new Dictionary<string, object>();
                    foreach (ConfigurationSection grandChild in grandChildren)
                    {
                        item[grandChild.Key] = grandChild;
                    }
                    list.Add(item);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[ERROR] Cannot read configuration section: " + Section + ". " + ex.Message);
            }
            return list;
        }

    }
}
