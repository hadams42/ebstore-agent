using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using System.Data;
using System.Data.SQLite;
using System.IO;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json;
using EbstoreShared;
using Newtonsoft.Json.Linq;

namespace EbstoreAgent.Services
{
    class EbstoreStorageService : IStorageService, IDisposable
    {
        private Map _Map;
        private bool _IsUploadsRunning = false;
        private bool _IsDownloadsRunning = false;
        private bool disposedValue;
        private StorageMode _StorageMode;

        //-----------------------------------------------------------------------------------------------------
        StorageMode IStorageService.StorageMode
        {
            get
            {
                return _StorageMode;
            }
        }

        //-----------------------------------------------------------------------------------------------------
        Storage IStorageService.Storage
        {
            get
            {
                return null;
            }
        }

        //-----------------------------------------------------------------------------------------------------
        Map IStorageService.Map
        {
            get
            {
                return _Map;
            }
        }

        //-----------------------------------------------------------------------------------------------------
        public EbstoreStorageService(Map Map, StorageMode StorageMode)
        {
            _Map = Map;
            _StorageMode = StorageMode;
        }

        //----------------------------------------------------------------------------------------------------------
        public string RootPath
        {
            get
            {
                return "";
            }
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<List<ObjectFileBase>> InventoryFiles(bool Recursive, bool GenerateManifest)
        {
            Console.WriteLine("Method not implemented");
            return null;
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<AgentResult> FileSync()
        {
            AgentResult result = new AgentResult();

            AgentLogger.LogInfo("filesync-start");
            int deletedFiles = 0;
            int uploadedFiles = 0;
            int filesInDbNotOnDisk = 0;

            _IsUploadsRunning = true;

            DateTime lastAutoRefresh = DateTime.MinValue;
            DateTime stopTime;
            if (Settings.MaxRuntimeMinutes == 0)
            {
                stopTime = DateTime.MaxValue;
            }
            else
            {
                stopTime = DateTime.Now.AddMinutes(Settings.MaxRuntimeMinutes);
            }

            while (_IsUploadsRunning)
            {
                try
                {
                    while (_IsUploadsRunning)
                    {
                        //Stop if max runtime has been exceeded
                        if (DateTime.Now > stopTime)
                        {
                            _IsUploadsRunning = false;
                        };

                        string queueJson = null;

                        //Retrieve a list of needed stripes 
                        using (WebClient wc = new WebClient())
                        {
                            wc.Proxy = null;
                            queueJson = wc.DownloadString(Settings.UploadQueueUrlTemplate);
                        }

                        //If queue is not empty, then process uploads
                        if (queueJson != null && queueJson != "" && queueJson != "[]")
                        {
                            List<MessageBase> queue = JsonConvert.DeserializeObject<List<MessageBase>>(queueJson);

                            //Loop through the list of stripes and upload as available
                            foreach (MessageBase m in queue)
                            {
                                if (m.Command.ToLower() == "upload")
                                {
                                    ObjectFileBase objectFile = Settings.DataAccess.ReadFileByHash(m.Hash, "ebstore");

                                    //If filename is returned and exists
                                    if (objectFile.Filename != null && objectFile.Filename != "" && File.Exists(objectFile.Filename))
                                    {
                                        await PostFile(m, objectFile);
                                        // Add to count of uploaded files
                                        uploadedFiles++;
                                    }
                                    else
                                    {
                                        Console.WriteLine("[ERROR] File is in DB but not on disk: " + objectFile.Filename);
                                        // Add to count of files in DB but not on disk: objectFile.Filename
                                        filesInDbNotOnDisk++;
                                    }
                                }
                                else if (m.Command.ToLower() == "delete" && m.MachineId != Settings.MachineId && Settings.IgnoreDelete == false)
                                {
                                    //Find path to this hash
                                    ObjectFileBase objectFile = Settings.DataAccess.ReadFileByHash(m.Hash, "ebstore");

                                    //If filename is returned and exists
                                    if (objectFile.Filename != null && objectFile.Filename != "" && File.Exists(objectFile.Filename))
                                    {
                                        Utilities.DeleteFile(objectFile.Filename);
                                        // Add to count of deleted files
                                        deletedFiles++;
                                    }
                                }

                                //Throttle throughput if needed
                                while (true && Settings.BandwidthThrottleMbs > 0)
                                {
                                    double secondsSinceStart = (DateTime.Now - Settings.StartTime).TotalSeconds;
                                    double bandwidthUsed = Settings.BytesTransfered * 8 / secondsSinceStart;
                                    if (Settings.BandwidthThrottleMbs > 0 && bandwidthUsed > (Settings.BandwidthThrottleMbs * 1024 * 1024))
                                    {
                                        Console.Write('-');
                                        Task.Delay(Settings.PingInterval < 1 ? 5000 : Settings.PingInterval).Wait();
                                        continue;
                                    }
                                    break;
                                }
                            }
                        }

                        Console.Write(".");
                        Task.Delay(Settings.PingInterval < 1 ? 5000 : Settings.PingInterval).Wait();
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("\r\n" + ex.Message);
                    AgentLogger.LogError("file-sync", ex.Message, 802, ex.StackTrace);
                }

                Console.WriteLine("\r\nUploads sleeping for 10 seconds.\r\n");
                Task.Delay(10000).Wait();
            }

            string msg = String.Empty;
            if (deletedFiles > 0)
            {
                msg = "Deleted file count: " + deletedFiles + " | ";
            }
            if (uploadedFiles > 0)
            {
                msg = msg + "Uploaded file count: " + deletedFiles + " | ";
            }
            if (String.IsNullOrEmpty(msg) == false)
            {
                AgentLogger.LogInfo("filesync-complete", msg.Substring(0,msg.Length - 3));
            }

            if (filesInDbNotOnDisk > 0)
            {
                AgentLogger.LogError("filesync-complete", "Files in DB but not on disk: " + filesInDbNotOnDisk);
            }

            return await Task.FromResult(result);
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<AgentResult> FileSyncBack()
        {
            AgentResult result = new AgentResult();
            AgentLogger.LogInfo("filesyncback-start");

            _IsDownloadsRunning = true;

            DateTime stopTime;
            if (Settings.MaxRuntimeMinutes == 0)
            {
                stopTime = DateTime.MaxValue;
            }
            else
            {
                stopTime = DateTime.Now.AddMinutes(Settings.MaxRuntimeMinutes);
            }

            while (_IsDownloadsRunning)
            {
                try
                {
                    while (_IsDownloadsRunning)
                    {
                        //Stop if max runtime has been exceeded
                        if (DateTime.Now > stopTime)
                        {
                            _IsDownloadsRunning = false;
                        };

                        //Tickle download queue  
                        string createDownloadUrl = Settings.CreateDownloadUrlTemplate;
                        using (WebClient wc = new WebClient())
                        {
                            wc.Proxy = null;
                            wc.DownloadString(createDownloadUrl);
                        }

                        //Retrieve download queue from download endpoint
                        string queueJson = null;
                        using (WebClient wc = new WebClient())
                        {
                            wc.Proxy = null;
                            queueJson = wc.DownloadString(Settings.DownloadQueueUrlTemplate);
                        }

                        //If queue is not empty, then process downloads
                        if (queueJson != null && queueJson != "" && queueJson != "[]")
                        {
                            //AgentLogger.LogInfo("filesyncback-start", "Sync queue found: " + JValue.Parse(queueJson).ToString(Formatting.Indented));
                            AgentLogger.LogInfo("filesyncback-start", "Sync queue found.");
                            //Check for enough drive space
                            if (Settings.MinimumFreeGb > 0)
                            {
                                if (Utilities.FreeGbOnDrive("downloads path here") < Settings.MinimumFreeGb)
                                {
                                    _IsDownloadsRunning = false;
                                    throw new Exception("Out of free disk space");
                                }
                            }

                            List<MessageBase> queue = JsonConvert.DeserializeObject<List<MessageBase>>(queueJson);
                            List<ObjectFileBase> syncList = new List<ObjectFileBase>();

                            //Loop through the list of stripes and download as available
                            foreach (MessageBase m in queue)
                            {
                                if (m.Command.ToLower() == "download")
                                {
                                    Console.WriteLine("\r\nDownloading " + m.Hash + " " + m.Stripe.ToString() + " " + m.StripeCount.ToString());

                                    //Save incoming stripe file
                                    string outputStripeFilename = Path.Combine(Settings.TempPath, m.Hash + "." + m.Stripe.ToString());
                                    string tempStripeFilename = outputStripeFilename + ".part";
                                    string downloadStripeUrl = Settings.DownloadStripeUrlTemplate.Replace("{hash}", m.Hash).Replace("{stripe}", m.Stripe.ToString());
                                    byte[] stripeBytes = null;
                                    using (WebClient wc = new WebClient())
                                    {
                                        wc.Proxy = null;
                                        stripeBytes = wc.DownloadData(downloadStripeUrl);
                                    }

                                    //Decrypt stripe file if required
                                    if (stripeBytes.Length > 0)
                                    {
                                        Settings.BytesTransfered += stripeBytes.Length;

                                        using (FileStream stream = System.IO.File.Create(tempStripeFilename))
                                        {
                                            if (Settings.EncryptFileTransfer == true)
                                            {
                                                byte[] decryptedBytes = Encryption.SimpleDecryptWithPassword(stripeBytes, Settings.SharedSecret);
                                                stream.Write(decryptedBytes, 0, decryptedBytes.Length);
                                            }
                                            else
                                            {
                                                stream.Write(stripeBytes, 0, stripeBytes.Length);
                                            }
                                        }
                                    }

                                    //Rename stripe file
                                    if (File.Exists(outputStripeFilename))
                                    {
                                        Utilities.DeleteFile(outputStripeFilename);
                                    }
                                    File.Move(tempStripeFilename, outputStripeFilename);

                                    //Detect if all stripes have been loaded
                                    bool fileMissing = false;
                                    for (int i = 0; i < m.StripeCount; i++)
                                    {
                                        string f = Path.Combine(Settings.TempPath, m.Hash + "." + i.ToString());
                                        if (File.Exists(f) == false)
                                        {
                                            fileMissing = true;
                                            break;
                                        }
                                    }

                                    //If all stripes are present, assemble file
                                    if (fileMissing == false)
                                    {
                                        //Process stripes if output file does not exist
                                        string outputPath = Path.Combine("downloads path here", m.ObjectId.ToString().Substring(0, 3), m.ObjectId.ToString().Substring(3, 3), m.ObjectId.ToString());
                                        if (Directory.Exists(outputPath) == false)
                                        {
                                            Directory.CreateDirectory(outputPath);
                                        }
                                        string outputFilename = Path.Combine(outputPath, m.Filename);
                                        string tempFilename = outputFilename + ".part";
                                        if (File.Exists(outputFilename) == false)
                                        {
                                            //Concat stripes together
                                            using (FileStream outputStream = new FileStream(tempFilename, FileMode.Create))
                                            {
                                                for (int i = 0; i < m.StripeCount; i++)
                                                {
                                                    string inputFile = Path.Combine(Settings.TempPath, m.Hash + "." + i.ToString());
                                                    using (FileStream inputStream = new FileStream(inputFile, FileMode.Open))
                                                    {
                                                        inputStream.CopyTo(outputStream);
                                                    }
                                                }
                                            }

                                            //Verify hash
                                            string outputHash = Utilities.CalculateMD5(tempFilename);

                                            if (outputHash == m.Hash)
                                            {
                                                //Rename
                                                File.Move(tempFilename, outputFilename);

                                                //Perform partial sync with server to remove from download queue
                                                FileInfo fi = new FileInfo(outputFilename);

                                                ObjectFileBase o = new ObjectFileBase();
                                                o.Filename = outputFilename;
                                                o.StorageId = "ebstore";
                                                o.Length = fi.Length;
                                                o.Hash = m.Hash;
                                                o.LastWriteTimeUtc = fi.LastWriteTimeUtc;
                                                o.ObjectId = m.ObjectId;

                                                //Save file to database
                                                Settings.DataAccess.MergeObjectFile(o);

                                                //Add object to sync list
                                                syncList.Add(o);
                                            }
                                            else
                                            {
                                                //Delete corrupt file
                                                Utilities.DeleteFile(outputFilename + ".part");
                                                result.ReturnValue = "Invalid file. Hashes do not match.";
                                            }
                                        }

                                        //Remove stripes from temp folder
                                        for (int i = 0; i < m.StripeCount; i++)
                                        {
                                            string f = Path.Combine(Settings.TempPath, m.Hash + "." + i.ToString());
                                            Utilities.DeleteFile(f);
                                        }
                                    }
                                }
                            }

                            //Sync with broker
                            using (Inventory inventory = new Inventory())
                            {
                                await inventory.Sync(syncList);
                            }

                            Console.Write("x");
                            AgentLogger.LogInfo("filesyncback-complete", "Files synced: " + syncList.Count);
                        }
                        Task.Delay(Settings.PingInterval < 1 ? 5000 : Settings.PingInterval).Wait();
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("\r\n" + ex.Message);
                    AgentLogger.LogError("filesyncback-process", ex.Message, 804, ex.StackTrace);
                }
                
                Console.WriteLine("\r\nDownloads sleeping for 10 seconds.\r\n");
                Task.Delay(10000).Wait();
            }

            return await Task.FromResult(result);
        }

        //-----------------------------------------------------------------------------------------------------
        private async Task PostFile(MessageBase m, ObjectFileBase objectFile)
        {
            //Retrieve reservation
            string reservationGuid = null;
            using (WebClient wc = new WebClient())
            {
                wc.Proxy = null;
                string url = Settings.ReservationUrlTemplate.Replace("{hash}", m.Hash).Replace("{stripe}", m.Stripe.ToString());
                reservationGuid = wc.DownloadString(url);
            }

            //If reservation is not empty, proceed with upload
            if (reservationGuid != null && reservationGuid != "")
            {
                //Extract stripe from file
                using (FileStream fs = new FileStream(objectFile.Filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    //Read in file
                    long startPosition = Settings.StripeSize * m.Stripe;
                    long? endPosition = Settings.StripeSize * (m.Stripe + 1);
                    if (endPosition > objectFile.Length) endPosition = objectFile.Length;
                    int bufferSize = Utilities.GetIntValue(endPosition - startPosition);
                    fs.Seek(startPosition, SeekOrigin.Begin);
                    byte[] buffer = new byte[bufferSize];
                    fs.Read(buffer, 0, bufferSize);
                    Settings.BytesTransfered += buffer.Length;

                    //Encrypt if enabled
                    byte[] encryptedBytes = null;
                    if (Settings.EncryptFileTransfer)
                    {
                        encryptedBytes = Encryption.SimpleEncryptWithPassword(buffer, Settings.SharedSecret);
                    }

                    //Send over HTTP 
                    HttpClient client = new HttpClient();
                    MultipartFormDataContent multiContent = new MultipartFormDataContent();
                    string comment = "[SLICE] From: " + Settings.MachineId + " Hash: " + m.Hash;
                    multiContent.Add(new ByteArrayContent(encryptedBytes == null ? buffer : encryptedBytes), "file", comment); // name must be "file"
                    string url = Settings.UploadUrlTemplate.Replace("{hash}", m.Hash).Replace("{stripe}", m.Stripe.ToString()).Replace("{reservation}", reservationGuid).Replace("{stripeCount}", m.StripeCount.ToString());
                    HttpResponseMessage response = await client.PostAsync(url, multiContent);

                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        Console.Write("\r\nUpload: " + objectFile.Filename + " " + m.Stripe.ToString() + " [OK]");
                        // This log may be too much as this method is called within a loop
                        AgentLogger.LogInfo("postfile-complete", "Post successful. URL: " + url + " | " + comment);
                    }
                    else
                    {
                        Console.Write("\r\nUpload: " + objectFile.Filename + " " + m.Stripe.ToString() + " [ERROR " + response.StatusCode + " " + response.ReasonPhrase + "]");
                        AgentLogger.LogError("postfile-complete", "Upload: " + objectFile.Filename + " " + m.Stripe.ToString() + " [ERROR " + response.StatusCode + " " + response.ReasonPhrase + "]", 803);
                    }
                }
            }
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<AgentResult> DownloadFile(string FileSystemObjectId, string FileSystemId, string OutputPath, bool MoveFile)
        {
            throw new NotImplementedException();
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<AgentResult> UploadFileAsync(string InputFilename, string OutputFilename, bool MoveFile)
        {
            throw new NotImplementedException();
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<AgentResult> DeleteFile(string FileSystemObjectId, string Filename)
        {
            throw new NotImplementedException();
        }

        //-----------------------------------------------------------------------------------------------------
        public Task<AgentResult> CreateRedirect(ObjectFileBase ObjectFile)
        {
            throw new Exception("Redirects are not supported by the Ebstore storage service.");
        }

        //-----------------------------------------------------------------------------------------------------
        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    // TODO: dispose managed state (managed objects)
                }

                // TODO: free unmanaged resources (unmanaged objects) and override finalizer
                // TODO: set large fields to null
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~BrokerStorageService()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }

        //-----------------------------------------------------------------------------------------------------
        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        AgentResult IStorageService.UploadFile(string InputFilename, string OutputFilename, bool MoveFile)
        {
            throw new NotImplementedException();
        }
    }
}
