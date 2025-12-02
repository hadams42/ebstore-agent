using EbstoreAgent.Services;
using EbstoreShared;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace EbstoreAgent
{
    public class Sync : IDisposable
    {
        private bool disposedValue;

        public Sync()
        {
        }

        //-----------------------------------------------------------------------------------------------------
        // Processes all enabled file maps
        //-----------------------------------------------------------------------------------------------------
        public async Task Execute()
        {
            while (true)
            {
                try
                {
                    await SyncFiles();
                }
                catch (Exception ex)
                {
                    //AgentLogger.LogError("syncfiles", ex.Message, 805, ex.StackTrace);
                    throw ex;
                }

                int delaySeconds = (Settings.RestartInterval < 0 ? 0 : Settings.RestartInterval);

                if (delaySeconds == 0) break;

                DateTime nextRuntime = new DateTime();
                nextRuntime = DateTime.Now.AddSeconds(delaySeconds+1);

                while (DateTime.Now < nextRuntime)
                {
                    TimeSpan remainingTime = (nextRuntime - DateTime.Now);
                    Console.WriteLine("[DELAY] Waiting " + remainingTime.ToString(@"d\.hh\:mm\:ss") + "s to restart process");
                    Task.Delay(10000).Wait();
                }

            }
        }

        //-----------------------------------------------------------------------------------------------------
        private async Task SyncFiles()
        {
            //Process all file sync maps
            AgentLogger.LogInfo("syncfiles-start");
            int mapCount = 0;
            int storageCount = 0;

            foreach (Map m in Settings.FileMaps.FindByDirection(MapList.MapDirection.FileSync))
            {
                Console.WriteLine("\r\n[BEGIN_MAP] {0}", mapCount);

                //Find intake storage unit 
                StorageSwitch intakeStorage = null;
                foreach (Storage s1 in m.IntakeList.Items.Values)
                {
                    intakeStorage = new StorageSwitch(s1, m, StorageMode.Intake);
                    if (m.Mirror)
                    {
                        break; //Ignore any items after the first one if we are mirroring
                    }


                    //Inventory intake
                    Console.WriteLine("\r\n[BEGIN_MAP] Starting to inventory intake folders...");
                    List<ObjectFileBase> intakeFileList = await intakeStorage.Service.InventoryFiles(Recursive: m.Recursive, GenerateManifest: true);
                    Console.WriteLine("\r\n[SYNCFILES] Intake list is {0} files long", intakeFileList.Count());

                    // TODO: capture intakelist count for logging
                    //Sync items from intake to each output 
                    foreach (Storage s2 in m.OutputList.Items.Values)
                    {
                        StorageSwitch outputStorage = new StorageSwitch(s2, m, StorageMode.Output);

                        //Copy missing files left to right
                        Console.WriteLine("\r\n[SYNCFILES] Beginning compare for sync...");
                        List<SyncItem> syncList = await CompareForSync(intakeStorage.Service, intakeFileList, outputStorage.Service, m);
                        await PerformSync(intakeStorage.Service, outputStorage.Service, syncList, m);

                        //Delete output files that no longer exist in the intake if requested
                        if (m.Mirror)
                        {
                            Console.WriteLine("\r\n[SYNCFILES] Beginning compare for mirror...");
                            List<SyncItem> mirrorList = await CompareForOutputMirror(intakeStorage.Service, intakeFileList, outputStorage.Service, m);
                            await PerformSync(intakeStorage.Service, outputStorage.Service, mirrorList, m);
                        }

                        //Purge expired files if requested
                        if (m.PurgeExpiredFiles)
                        {
                            Console.WriteLine("\r\n[SYNCFILES] Beginning compare for purge...");
                            List<SyncItem> purgeList = await CompareForPurge(intakeStorage.Service, outputStorage.Service, m);
                            await PerformSync(intakeStorage.Service, outputStorage.Service, purgeList, m);
                        }
                        storageCount++;

                    }
                }
                mapCount++;
            }
            AgentLogger.LogInfo("syncfiles-complete", "Map count: " + mapCount + ", Storage count: " + storageCount);
        }

        //-----------------------------------------------------------------------------------------------------
        // Processes all enabled inventory maps
        //-----------------------------------------------------------------------------------------------------
        public async Task PerformInventory()
        {

            if (Settings.InventoryMaps == null || Settings.InventoryMaps.AllItems.Count == 0)
            {
                Console.WriteLine("[ERROR] No inventory_maps specified in config.json.");
                return;
            }

            Console.WriteLine("\r\n[BEGIN_INVENTORY]");

            //Process all inventory maps
            foreach (Map m in Settings.InventoryMaps.AllItems)
            {
                //Find intake storage unit 
                foreach (Storage s in m.IntakeList.Items.Values)
                {
                    Console.WriteLine("  Storage ID: {0}", s.Id);
                    StorageSwitch storage = new StorageSwitch(s, m, StorageMode.Intake);
                    await storage.Service.InventoryFiles(Recursive: m.Recursive, GenerateManifest: true);
                }
            }

            Console.WriteLine("[END_INVENTORY]");
        }


        //-----------------------------------------------------------------------------------------------------
        private string GetRelativePath(string RootPath, string Filename, bool IgnorePath)
        {
            if (IgnorePath)
            {
                return Path.GetFileName(Filename);
            }
            else if (RootPath != null && RootPath != "")
            {
                return Path.GetRelativePath(RootPath, Filename).Replace("\\", "/");
            }
            else
            {
                return Filename;
            }
        }

        //-----------------------------------------------------------------------------------------------------
        private async Task<List<SyncItem>> CompareForSync(IStorageService IntakeStorage, List<ObjectFileBase> IntakeFileList, IStorageService OutputStorage, Map Map)
        {

            Console.WriteLine("[COMPARE] Begin Compare for Sync. Id: " + IntakeStorage.Storage.Id + " / " + OutputStorage.Storage.Id );

            //Inventory output
            List<ObjectFileBase> outputFileList = await OutputStorage.InventoryFiles(Recursive: Map.Recursive, GenerateManifest: Map.EnableOutputManifest);

            //Create hash list 
            Dictionary<string, ObjectFileBase> outputHashList = new Dictionary<string, ObjectFileBase>();
            foreach (ObjectFileBase outputFile in outputFileList)
            {
                //Create relative output path
                string existingOutputFilename = GetRelativePath(OutputStorage.RootPath, outputFile.Filename, Map.IgnorePath);
                if (Map.IgnoreCase) existingOutputFilename = existingOutputFilename.ToLower();
                outputHashList[existingOutputFilename] = outputFile;
                //Console.WriteLine("Registering output file: {0}", existingOutputFilename);
            }

            Console.WriteLine("[COMPARE] Processing intake file list. Id: " + IntakeStorage.Storage.Id);

            //Compare intake files to output files looking for files missing in output
            Dictionary<string, SyncItem> syncList = new Dictionary<string, SyncItem>();
            foreach (ObjectFileBase intakeFile in IntakeFileList)
            {
                //Find relative path for intake file
                string newOutputFilename = GetRelativePath(IntakeStorage.RootPath, intakeFile.Filename, Map.IgnorePath);
                string newOutputFilenameKey;
                if (Map.IgnoreCase == true) {
                    newOutputFilenameKey = newOutputFilename.ToLower();
                }
                else
                {
                    newOutputFilenameKey = newOutputFilename;
                }

                //Find matches
                MatchCollection includeMatches = Map.Include.Matches(newOutputFilename, Filter.MatchType.Intake);

                //Update canonical name if expected
                if (Map.FilterEnabled == true && includeMatches != null && includeMatches.Count > 0)
                {
                    string outputPath = Map.Include.FillTemplate(Filter.MatchType.Intake, Filter.TemplateType.Path, intakeFile);
                    if (outputPath != null)
                    {
                        newOutputFilename = outputPath;
                        if (Map.IgnoreCase)
                        {
                            newOutputFilenameKey = newOutputFilename.ToLower();
                        }
                        else
                        {
                            newOutputFilenameKey = newOutputFilename;
                        }
                    }
                    else
                    {
                        Console.WriteLine("[WARNING] Cannot fill output template. Using filename: " + newOutputFilename);
                    }
                }

                //Console.WriteLine("Looking for intake file: {0} in output storage.", newOutputFilenameKey);

                //If we find a match, then skip
                if (outputHashList.ContainsKey(newOutputFilenameKey))
                {
                    //If we are deleting matching files, then delete now
                    if (Map.Mode == MapMode.Delete)
                    {
                        SyncItem deleteItem = new SyncItem();
                        deleteItem.IntakeFile = intakeFile;
                        deleteItem.OutputFile = outputHashList[newOutputFilenameKey];
                        deleteItem.Mode = MapMode.Delete;

                        if (syncList.ContainsKey(deleteItem.OutputFile.Filename) == false)
                        {
                            syncList[deleteItem.OutputFile.Filename] = deleteItem;
                        }
                        syncList[deleteItem.OutputFile.Filename] = deleteItem;
                    }

                    if (Settings.WhatIf)
                    {
                        Console.WriteLine("[WHATIF] CompareForSync Match INTAKE_FILEID: {0} INTAKE_FILE: {1} OUTPUT_FILENAME_KEY: {2} OUTPUT_FILENAME {3} ", intakeFile.FileSystemObjectId, intakeFile.Filename, newOutputFilenameKey, newOutputFilename);
                    }

                    continue;
                }

                //If file is not found, then add to sync list

                //Create sync object
                SyncItem syncItem = new SyncItem();
                syncItem.Mode = Map.Mode;

                //Create output file object
                ObjectFileBase outputFile = new ObjectFileBase();
                outputFile.StorageId = OutputStorage.Storage.Id;

                outputFile.ObjectId = Utilities.TransformCase(intakeFile.ObjectId, Map.TransformCase);
                outputFile.Filename = Utilities.TransformCase(newOutputFilename, Map.TransformCase);

                //Determine output object type
                switch (OutputStorage.Storage.ObjectType)
                {
                    case ObjectType.File:
                        break;
                    case ObjectType.Redirect:
                        outputFile.Url = Utilities.TransformCase(intakeFile.Url, Map.TransformCase);
                        break;
                }

                //Add to list if a matching filename does not already exist
                if (syncList.ContainsKey(outputFile.Filename) == false)
                {
                    syncItem.IntakeFile = intakeFile;
                    syncItem.OutputFile = outputFile;
                    syncList[syncItem.OutputFile.Filename] = syncItem;

                    if (Settings.WhatIf)
                    {
                        Console.WriteLine("[WHATIF] CompareForSync NewKey INTAKE_FILEID: {0} INTAKE_FILE: {1} OUTPUT_FILEID: {2} OUTPUT_FILE {3} ",intakeFile.FileSystemObjectId,  intakeFile.Filename, outputFile.FileSystemObjectId, outputFile.Filename);
                    }
                }
                else
                {
                    if (Settings.WhatIf)
                    {
                        Console.WriteLine("[WHATIF] CompareForSync KeyExists INTAKE_FILEID: {0} INTAKE_FILE: {1} OUTPUT_FILEID: {2} OUTPUT_FILE {3} ", intakeFile.FileSystemObjectId, intakeFile.Filename, outputFile.FileSystemObjectId, outputFile.Filename);
                    }
                }
            }

            return syncList.Values.ToList();
        }

        //-----------------------------------------------------------------------------------------------------
        private async Task<List<SyncItem>> CompareForOutputMirror(IStorageService IntakeStorage, List<ObjectFileBase> IntakeFileList, IStorageService OutputStorage, Map Map)
        {
            //Perform sql query that returns output files that no longer exist in the intake
            List<ObjectFileBase> fileList = Settings.DataAccess.ReadOrphanedOutputFiles(IntakeStorage.Storage.Id, OutputStorage.Storage.Id);
            Dictionary<string, SyncItem> syncList = new Dictionary<string, SyncItem>();

            //Mark each file to be deleted
            foreach (ObjectFileBase i in fileList)
            {
                //Add file to be deleted to the sync list
                SyncItem syncItem = new SyncItem();
                syncItem.IntakeFile = null;
                syncItem.OutputFile = i;
                syncItem.Mode = MapMode.Delete;
                syncList[i.Filename] = syncItem;

                if (Settings.WhatIf)
                {
                    Console.WriteLine("[WHATIF] CompareForOutputMirror FILEID: {0} FILE: {1} ", i.FileSystemObjectId, i.Filename);
                }
            }

            return syncList.Values.ToList();
        }

        //-----------------------------------------------------------------------------------------------------
        private async Task<List<SyncItem>> CompareForPurge(IStorageService IntakeStorage, IStorageService OutputStorage, Map Map)
        {
            //Read database and remove missing files
            DateTime expirationDate = DateTime.Now.Subtract(new TimeSpan(Map.MaxAge, 0, 0, 0));
            List<ObjectFileBase> fileList = Settings.DataAccess.ReadExpiredFiles(IntakeStorage.Storage.Id, OutputStorage.Storage.Id, expirationDate.ToString("o"));
            Dictionary<string, SyncItem> syncList = new Dictionary<string, SyncItem>();

            //Mark each file to be deleted
            foreach (ObjectFileBase i in fileList)
            {
                //Add file to be deleted to the sync list
                SyncItem syncItem = new SyncItem();
                syncItem.IntakeFile = i;
                syncItem.OutputFile = null;
                syncItem.Mode = MapMode.Delete;
                syncList[i.Filename] = syncItem;

                if (Settings.WhatIf)
                {
                    Console.WriteLine("[WHATIF] CompareForPurge FILEID: {0} FILE: {1} ", i.FileSystemObjectId, i.Filename);
                }

            }

            return syncList.Values.ToList();
        }


        //-----------------------------------------------------------------------------------------------------
        private async Task PerformSync(IStorageService IntakeStorage, IStorageService OutputStorage, List<SyncItem> SyncList, Map Map)
        {
            string intakeStorageId = IntakeStorage.Storage.Id;
            string outputStorageId = OutputStorage.Storage.Id;
            int fileCount = 0;

            Console.WriteLine("[SYNC] Syncing {0} and {1}", IntakeStorage.Storage.Id, OutputStorage.Storage.Id);
            AgentLogger.LogInfo("syncfiles-process", "Syncing " + IntakeStorage.Storage.Id + " and " + OutputStorage.Storage.Id);
            string tempFolder = Path.Combine(Settings.TempPath, Path.GetRandomFileName());
            var exceptions = new ConcurrentQueue<Exception>();
            Dictionary<string, int> counts = new Dictionary<string, int>();

            try
            {
                var partitioner = Partitioner.Create(SyncList, EnumerablePartitionerOptions.NoBuffering);

                //https://markheath.net/post/async-antipatterns [why not use use parallel foreach here]
                //Parallel.ForEach(partitioner, new ParallelOptions { MaxDegreeOfParallelism = Settings.MaxParallelism }, async i =>

                foreach (SyncItem i in SyncList)
                {

                    try
                    {
                        Console.Write("+");

                        //Skip files that are too large
                        if (i.IntakeFile != null && Settings.MaxFileSize > 0 && i.IntakeFile.Length > Settings.MaxFileSize)
                        {
                            Console.WriteLine("[SKIPPING] {0} -> {1} (File Too Large)", i.IntakeFile.Filename, i.OutputFile.Filename);
                            //Create directory path if it doesn't exist
                            if (Settings.SkipLogPath != String.Empty)
                            {
                                System.IO.FileInfo file = new System.IO.FileInfo(Settings.SkipLogPath);
                                file.Directory.Create(); // If the directory already exists, this method does nothing.
                                System.IO.File.AppendAllText(Settings.SkipLogPath, "[SKIPPING]\t" + DateTime.Now.ToString() + "\tSYNC\t" + IntakeStorage.Storage.Id + "\t" + i.IntakeFile.Filename + "\tFile too large\r\n");
                            }
                            counts["Skipped-FileTooLarge"] = counts.GetValueOrDefault("Skipped-FileTooLarge", 0) + 1;
                            continue;
                        }

                        //If we are deleting this file
                        if (i.Mode == MapMode.Delete)
                        {
                            //Delete intake file if specified
                            if (i.IntakeFile != null)
                            {
                                AgentResult r = await IntakeStorage.DeleteFile(i.IntakeFile.FileSystemObjectId, i.IntakeFile.Filename);
                                if (r.Success == false)
                                {
                                    Console.WriteLine("[DELETE FAILED] {0} (Intake Map)", i.IntakeFile.Filename);
                                    counts[intakeStorageId + "-DeletionsFailed"] = counts.GetValueOrDefault(intakeStorageId + "-DeletionsFailed", 0) + 1;
                                }
                                else
                                {
                                    Settings.BytesTransfered += Utilities.GetLongValue(64000);
                                    Console.WriteLine("[DELETED] {0} (Intake Map)", i.IntakeFile.Filename);
                                    counts[intakeStorageId + "-Deletions"] = counts.GetValueOrDefault(intakeStorageId + "-Deletions", 0) + 1;
                                }
                            }

                            //Delete output file if specified
                            if (i.OutputFile != null)
                            {
                                AgentResult r = await OutputStorage.DeleteFile(i.OutputFile.FileSystemObjectId, i.OutputFile.Filename);
                                if (r.Success == false)
                                {
                                    Console.WriteLine("[DELETE FAILED] {0} (Output Map)", i.OutputFile.Filename);
                                    counts[outputStorageId + "-DeletionsFailed"] = counts.GetValueOrDefault(outputStorageId + "-DeletionsFailed", 0) + 1;
                                }
                                else
                                {
                                    Settings.BytesTransfered += Utilities.GetLongValue(64000);
                                    Console.WriteLine("[DELETED] {0} (Output Map)", i.OutputFile.Filename);
                                    counts[outputStorageId + "-Deletions"] = counts.GetValueOrDefault(outputStorageId + "-Deletions", 0) + 1;
                                }
                            }
                        }

                        //If we are only creating redirects
                        else if (OutputStorage.Storage.ObjectType == ObjectType.Redirect)
                        {
                            await OutputStorage.CreateRedirect(i.OutputFile);
                            Settings.BytesTransfered += Utilities.GetLongValue(64000);
                            Console.WriteLine("[SYNCED] {0} -> {1}", i.IntakeFile.Filename, i.OutputFile.Filename);
                            counts[outputStorageId + "-Redirect"] = counts.GetValueOrDefault(outputStorageId + "-Redirect", 0) + 1;
                        }

                        //If both intake and output are SMB, then copy directly
                        else if (IntakeStorage.Storage.Service == ServiceType.SMB && OutputStorage.Storage.Service == ServiceType.SMB)
                        {
                            await ((SmbStorageService)OutputStorage).CopyFile(i.IntakeFile.Filename, i.OutputFile.Filename, i.Mode == MapMode.Copy ? false : true);
                            Settings.BytesTransfered += Utilities.GetLongValue(i.IntakeFile.Length);
                            Console.WriteLine("[SYNCED] {0} -> {1}", i.IntakeFile.Filename, i.OutputFile.Filename);
                            counts["Synced"] = counts.GetValueOrDefault("Synced", 0) + 1;
                            fileCount++;
                        }

                        //Else upload to output storage
                        else
                        {
                            string sourceFilename = null;
                            bool useTemp = false;

                            //If intake is not SMB then download to temp
                            if (IntakeStorage.Storage.Service != ServiceType.SMB)
                            {
                                useTemp = true;

                                //Calculate temp filename
                                string tempFilename = Path.Combine(tempFolder, i.OutputFile.Filename).Replace("\\", "/");

                                //Download from intake to temp storage
                                await IntakeStorage.DownloadFile(i.IntakeFile.FileSystemObjectId, i.OutputFile.Filename, tempFilename, i.Mode == MapMode.Move ? true : false);

                                Settings.BytesTransfered += Utilities.GetLongValue(i.IntakeFile.Length);

                                sourceFilename = tempFilename;
                            }
                            //Else use current location as the source
                            else
                            {
                                useTemp = false;
                                sourceFilename = i.IntakeFile.Filename;
                            }

                            //Upload to output storage
                            //AgentResult r = await OutputStorage.UploadFileAsync(sourceFilename, i.OutputFile.Filename, useTemp ? true : false);
                            AgentResult r = OutputStorage.UploadFile(sourceFilename, i.OutputFile.Filename, useTemp ? true : false);
                            if (r.Success == false)
                            {
                                Console.WriteLine("[FAILED] {0} -> {1} ({2})", i.IntakeFile.Filename, i.OutputFile.Filename, r.ReturnValue.ToString());
                                counts[outputStorageId + "-UploadFailed"] = counts.GetValueOrDefault(outputStorageId + "-UploadFailed", 0) + 1;
                            }
                            else
                            {
                                Settings.BytesTransfered += Utilities.GetLongValue(i.IntakeFile.Length);
                                Console.WriteLine("[SYNCED] {0} -> {1}", i.IntakeFile.Filename, i.OutputFile.Filename);
                                fileCount++;
                                counts["Synced"] = counts.GetValueOrDefault("Synced", 0) + 1;
                            }

                            if (useTemp)
                            {
                                if (File.Exists(sourceFilename))
                                {
                                    File.Delete(sourceFilename);
                                }
                            }
                        }

                        ////Throttle throughput if needed
                        //while (Settings.BandwidthThrottleMbs > 0)
                        //{
                        //    double secondsSinceStart = (DateTime.Now - Settings.StartTime).TotalSeconds;
                        //    double bandwidthUsed = Settings.BytesTransfered * 8 / secondsSinceStart;

                        //    if (Settings.BandwidthThrottleMbs > 0 && bandwidthUsed > (Settings.BandwidthThrottleMbs * 1024 * 1024))
                        //    {
                        //        Task.Delay(100).Wait();
                        //        continue;
                        //    }
                        //    Console.WriteLine("[THROTTLE]");
                        //    break;
                        //}
                    }

                    // Store the exception and continue with the loop.
                    catch (Exception e)
                    {
                        exceptions.Enqueue(e);
                        Console.WriteLine(e.Message + " | " + e.StackTrace);
                    }
                }
            }
            catch(AggregateException ae)
            {
                var ignoredExceptions = new List<Exception>();
                // This is where you can choose which exceptions to handle.
                foreach (var ex in ae.Flatten().InnerExceptions)
                {
                    if (ex is ArgumentException)
                        Console.WriteLine(ex.Message);
                    else
                        ignoredExceptions.Add(ex);
                }
                if (ignoredExceptions.Count > 0) throw new AggregateException(ignoredExceptions);
            }

            Console.WriteLine("[END_MAP] Synced {0} Files", fileCount);
            //log counts
            string msg = "Synced " + OutputStorage.Storage.Id + " to " + IntakeStorage.Storage.Id + ".";
            if (counts.Count < 1)
            {
                msg += " Files are already synced.";
            }
            AgentLogger.LogInfo("sync-complete", msg, counts);

            //Re-inventory output
            if (fileCount > 0 && Map.EnableOutputManifest == true)
            {
                Console.WriteLine("[INVENTORY] Reinventorying: ", OutputStorage.Storage.Id);
                await OutputStorage.InventoryFiles(Recursive: Map.Recursive, GenerateManifest: Map.EnableOutputManifest);
            }
        }

        //-----------------------------------------------------------------------------------------------------
        public void Dispose()
        {

        }
    }
}
