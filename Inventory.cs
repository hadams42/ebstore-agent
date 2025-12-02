using EbstoreShared;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace EbstoreAgent
{
    public class Inventory : IDisposable
    {
        private bool disposedValue;

        public Inventory()
        {
        }

        //-----------------------------------------------------------------------------------
        public async Task Rescan(bool QuickRefresh, bool ClearDb = false)
        {
            // Logging may be unnecessary as it is a part of the complete Inventory routine.
            int storageCount = 0;
            int mapCount = 0;
            
            AgentLogger.LogInfo("rescan-start", "Rescan starting and db WILL " + (ClearDb ? "" : "NOT") + " be cleared.");

            //Process all upload maps
            foreach (Map m in Settings.FileMaps.FindByDirection(MapList.MapDirection.Upload))
            {
                mapCount++;
                //Process each storage unit 
                foreach (Storage s in m.IntakeList.Items.Values)
                {
                    storageCount++;
                    if (ClearDb)
                    {
                        //Delete all object files from db
                        Settings.DataAccess.DeleteObjectFiles(s.Id);
                    }

                    if (QuickRefresh == false || (QuickRefresh == true && s.ReadOnly == true))
                    {
                        using (StorageSwitch sw = new StorageSwitch(s, m, StorageMode.Undefined))
                        {
                            await sw.Service.InventoryFiles(Recursive: true, GenerateManifest: false);
                        }
                    }
                }
            }
            AgentLogger.LogInfo("rescan-complete", storageCount + "storages scanned from " + mapCount + "maps.");
        }

        //-----------------------------------------------------------------------------------
        public async Task Rebuild()
        {
            await Rescan(false, true);
        }

        //-----------------------------------------------------------------------------------
        public async Task Sync()
        {
            int mapCount = 0;
            int storageCount = 0;

            AgentLogger.LogInfo("sync-start");

            try
            {
                //Process all upload maps
                foreach (Map map in Settings.FileMaps.FindByDirection(MapList.MapDirection.Upload))
                {
                    //Process each storage unit 
                    foreach (Storage s in map.IntakeList.Items.Values)
                    {
                        //Prepare remote machine
                        Console.Write("\r\nPreparing remote machine for sync...");
                        string clearResultString = null;
                        using (WebClient wc = new WebClient())
                        {
                            wc.Proxy = null;
                            clearResultString = wc.DownloadString(Settings.SyncPrepUrlTemplate);
                        }
                        Console.Write("Done\r\n");

                        //Clear all local sync flags
                        Console.Write("\r\nSetting local records as unsynced for this machine...");
                        Settings.DataAccess.ClearSyncFlags(s.Id);
                        Console.Write("Done\r\n");

                        //Check if there are records to sync
                        int PendingSyncCount = Settings.DataAccess.ReadPendingSyncCount(s.Id);

                        //Loop through records one batch at a time
                        while (PendingSyncCount > 0)
                        {
                            
                            Console.WriteLine("There are " + PendingSyncCount.ToString() + " records left to sync.");

                            List<ObjectFileBase> fileList = Settings.DataAccess.ReadPendingSync(s.Id);

                            //Serialize and send the file object list to the server
                            if (fileList.Count > 0)
                            {
                                //Serialize
                                string jsonString = JsonConvert.SerializeObject(fileList, Formatting.Indented);
                                string jsonFilename = Path.Combine(Settings.TempPath, System.Guid.NewGuid().ToString());

                                //Encrypt
                                byte[] jsonBytes = Encoding.UTF8.GetBytes(jsonString);
                                byte[] encryptedBytes = Encryption.SimpleEncryptWithPassword(jsonBytes, Settings.SharedSecret);

                                //Write to files
                                File.WriteAllBytes(jsonFilename + ".sync", encryptedBytes);
                                File.WriteAllText(jsonFilename + ".json", jsonString);

                                //Post to server
                                HttpClient client = new HttpClient();
                                string url = Settings.SyncBatchUrlTemplate;
                                Console.WriteLine("Sending encrypted DB sync file to: " + url);
                                string comment = "[SYNC] From: " + Settings.MachineId;
                                client.Timeout = new TimeSpan(0, 0, Settings.RequestTimeout); ;
                                MultipartFormDataContent multiContent = new MultipartFormDataContent();
                                multiContent.Add(new ByteArrayContent(encryptedBytes), "file", comment); // name must be "file"
                                HttpResponseMessage response = await client.PostAsync(url, multiContent);
                                Console.WriteLine("HTTP RESULT " + response.StatusCode + " " + response.ReasonPhrase);

                                //Process server response if result is OK
                                if (response.StatusCode == HttpStatusCode.OK)
                                {
                                    //Log response message
                                    string msg = await response.Content.ReadAsStringAsync();
                                    Console.WriteLine(msg);

                                    Console.Write("Setting local sync flags...");
                                        
                                    //Mark these file objects as synced using a single transaction
                                    using (var transaction = Settings.DataAccess._DbConnection.BeginTransaction())
                                    {
                                        var c = Settings.DataAccess._DbConnection.CreateCommand();
                                        c.Transaction = transaction;

                                        foreach (ObjectFileBase of in fileList)
                                        {
                                            c.CommandText = "UPDATE ObjectFile SET IsSynced = 1 WHERE Filename = $filename";
                                            c.Parameters.AddWithValue("$filename", of.Filename);
                                            c.ExecuteNonQuery();
                                        }
                                        transaction.Commit();
                                    }
                                    Console.Write("Done\r\n");

                                }

                                //Log error if result is an error
                                else
                                {
                                    string msg = "ERROR: ";
                                    string resultContent = await response.Content.ReadAsStringAsync();
                                    try
                                    {
                                        Exception ex = JsonConvert.DeserializeObject<Exception>(resultContent);
                                        msg += ex.Message;
                                        if (ex.InnerException != null) msg += "\r\n" + ex.InnerException.Message;
                                    }
                                    catch
                                    {
                                        msg += "Unknown";
                                    }
                                    Console.WriteLine(msg);

                                    break;
                                }

                            }

                            //Read number of records left to sync
                            PendingSyncCount = Settings.DataAccess.ReadPendingSyncCount(s.Id);
                        }

                        //Finalize sync
                        Console.Write("\r\nFinalizing sync...");
                        using (WebClient wc = new WebClient())
                        {
                            wc.Proxy = null;
                            clearResultString = wc.DownloadString(Settings.SyncFinalizeUrlTemplate);
                        }
                        storageCount++;
                        Console.Write("Done\r\n");

                        string message = "Synced {storageCount} files in {storageId}.";
                        message = message.Replace("{storageCount}", storageCount.ToString());
                        message = message.Replace("{storageId}", s.Id);
                        AgentLogger.LogInfo("sync-complete", message);
                    }
                    mapCount++;
                }
            }
            catch (Exception ex)
            {
                string msg = ex.Message;
                if (ex.InnerException != null) msg += "\r\n" + ex.InnerException.Message;
                Console.WriteLine("[An error occurred during sync] " + msg);
                AgentLogger.LogError("sync-process", ex.Message, 805, ex.StackTrace);
            }

            string completeMsg = "{storageCount} synced from {mapCount} maps.";
            completeMsg = completeMsg.Replace("{storageCount}", storageCount.ToString());
            completeMsg = completeMsg.Replace("{mapCount}", mapCount.ToString());
            AgentLogger.LogInfo("sync-complete", completeMsg);
        }

        //-----------------------------------------------------------------------------------
        public async Task Sync(List<ObjectFileBase> SyncList)
        {
            try
            {
                AgentLogger.LogInfo("sync-start", "Number of files to sync: " + SyncList.Count);
                //Prepare remote machine
                Console.Write("\r\nPreparing remote machine for sync...");
                string clearResultString = null;
                using (WebClient wc = new WebClient())
                {
                    wc.Proxy = null;
                    clearResultString = wc.DownloadString(Settings.SyncPrepUrlTemplate);
                }
                Console.Write("Done\r\n");
                AgentLogger.LogInfo("sync-process", "Remote machine ready for sync.");
                
                //Serialize
                string jsonString = JsonConvert.SerializeObject(SyncList, Formatting.Indented);
                string jsonFilename = Path.Combine(Settings.TempPath, System.Guid.NewGuid().ToString());

                //Encrypt
                byte[] jsonBytes = Encoding.UTF8.GetBytes(jsonString);
                byte[] encryptedBytes = Encryption.SimpleEncryptWithPassword(jsonBytes, Settings.SharedSecret);

                //Write to files
                File.WriteAllBytes(jsonFilename + ".sync", encryptedBytes);
                File.WriteAllText(jsonFilename + ".json", jsonString);

                //Post to server
                HttpClient client = new HttpClient();
                string url = Settings.SyncBatchUrlTemplate;
                Console.WriteLine("Sending encrypted DB partial sync file to: " + url);
                string comment = "[SYNC] From: " + Settings.MachineId;
                client.Timeout = new TimeSpan(0, 0, Settings.RequestTimeout); ;
                MultipartFormDataContent multiContent = new MultipartFormDataContent();
                multiContent.Add(new ByteArrayContent(encryptedBytes), "file", comment); // name must be "file"
                HttpResponseMessage response = await client.PostAsync(url, multiContent);
                Console.WriteLine("HTTP RESULT " + response.StatusCode + " " + response.ReasonPhrase);

                //Process server response if result is OK
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    //Log response message
                    string msg = await response.Content.ReadAsStringAsync();
                    Console.WriteLine(msg);

                    Console.Write("Setting local sync flags...");

                    //Mark these file objects as synced in a single transaction
                    using (var transaction = Settings.DataAccess._DbConnection.BeginTransaction())
                    {
                        var c = Settings.DataAccess._DbConnection.CreateCommand();
                        c.Transaction = transaction;

                        foreach (ObjectFileBase of in SyncList)
                        {
                            c.CommandText = "UPDATE ObjectFile SET IsSynced = 1 WHERE Filename = $filename";
                            c.Parameters.AddWithValue("$filename", of.Filename);
                            c.ExecuteNonQuery();
                        }
                        transaction.Commit();
                    }
                    Console.Write("Done\r\n");
                    AgentLogger.LogInfo("sync-complete");

                }
                //Log error if result is an error
                else
                {
                    string msg = "ERROR: ";
                    string resultContent = await response.Content.ReadAsStringAsync();
                    try
                    {
                        Exception ex = JsonConvert.DeserializeObject<Exception>(resultContent);
                        msg += ex.Message;
                        if (ex.InnerException != null) msg += "\r\n" + ex.InnerException.Message;
                    }
                    catch
                    {
                        msg += "Unknown";
                    }
                    Console.WriteLine(msg);
                }

                //Finalize sync
                Console.Write("\r\nFinalizing sync...");
                using (WebClient wc = new WebClient())
                {
                    wc.Proxy = null;
                    wc.DownloadString(Settings.SyncFinalizePartialUrlTemplate);
                }
                Console.Write("Done\r\n");
            }
            catch (Exception ex)
            {
                string msg = ex.Message;
                if (ex.InnerException != null) msg += "\r\n" + ex.InnerException.Message;
                Console.WriteLine("[An error occurred during partial sync] " + msg);
            }

        }

        //-----------------------------------------------------------------------------------
        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                }

                disposedValue = true;
            }
        }


        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }




    }
}
