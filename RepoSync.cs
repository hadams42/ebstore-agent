using EbstoreShared;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace EbstoreAgent
{
    public class RepoSync : IDisposable
    {
        private bool disposedValue;


        public RepoSync()
        {
           
        }

        #region Delete Methods

        //-----------------------------------------------------------------------------------------------------
        public async Task<bool> Delete()
        {
            try
            {
                //Quit now if we are supposed to ignore deletes
                if (Settings.IgnoreDelete)
                {
                    Console.WriteLine("Settings IgnoreDelete=True. Cannot process deletes.");
                    return await Task.FromResult(true);
                }

                if (Settings.RepoMaps == null || Settings.RepoMaps.AllItems.Count == 0)
                {
                    Console.WriteLine("[ERROR] No repo_maps specified in config.json.");
                    return await Task.FromResult(false);
                }

                Console.WriteLine("Processing deletes");

                //Loop through delete maps
                List<Map> deleteMapList = Settings.RepoMaps.FindByMode(new MapMode[] { MapMode.Delete });
                foreach (Map deleteMap in deleteMapList)
                {
                    //Find first (and only expected) intake storage unit
                    StorageSwitch intakeStorage = null;
                    foreach (Storage s in deleteMap.IntakeList.Items.Values)
                    {
                        intakeStorage = new StorageSwitch(s, deleteMap, StorageMode.Intake);
                        break; //Ignore any items after the first one
                    }

                    //Loop through folders in intake storage
                    foreach (string d in Directory.GetDirectories(intakeStorage.Service.Storage.Path))
                    {
                        if (Directory.GetFiles(d).Length == 0) continue;

                        if (Path.GetFileName(d).StartsWith("~")) continue;
                        if (Path.GetFileName(d).StartsWith("^")) continue;

                        //Move files to local repository and sync with broker
                        foreach (string f in Directory.GetFiles(d))
                        {
                            string hash = Utilities.CalculateMD5(f);

                            //Delete files from local repository
                            List<ObjectFileBase> fileList = Settings.DataAccess.ReadFileListByHash(hash, intakeStorage.Service.Storage.Id);
                            foreach (ObjectFileBase file in fileList)
                            {
                                File.Delete(file.Filename);
                            }

                            //Delete files from local database
                            Settings.DataAccess.DeleteObjectFileByHash(hash, intakeStorage.Service.Storage.Id);

                            //Send delete message to broker
                            string url = Settings.DeleteFileUrlTemplate.Replace("{hash}", hash);
                            using (WebClient wc = new WebClient())
                            {
                                wc.Proxy = null;
                                string result = wc.DownloadString(url);
                                if (result == "false")
                                {
                                    throw new Exception("Error submitting delete file command to broker.");
                                }
                            }
                        }

                        //Rename file in queue to indicate it has been processed
                        string processFolderName = Path.Combine(Path.GetDirectoryName(d), "~" + Path.GetFileName(d));
                        Directory.Move(d, processFolderName);
                    }
                }

                return await Task.FromResult(true);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[ERROR] Cannot proces deletes. Error: " + ex.Message);
                return await Task.FromResult(false);
            }
        }

        #endregion

        #region Intake Methods

        //-----------------------------------------------------------------------------------------------------
        public async Task<bool> Intake()
        {
            try
            {
                Console.WriteLine("Processing intake folder");

                //Loop through intake maps
                List<Map> intakeMapList = Settings.RepoMaps.FindByMode(new MapMode[] { MapMode.Copy, MapMode.Move });
                foreach (Map intakeMap in intakeMapList)
                {
                    //Find first (and only expected) intake storage unit
                    StorageSwitch intakeStorage = null;
                    foreach (Storage s in intakeMap.IntakeList.Items.Values)
                    {
                        intakeStorage = new StorageSwitch(s, intakeMap, StorageMode.Intake);
                        break; //Ignore any items after the first one
                    }

                    //Find first (and only expected) writable output storage unit
                    StorageSwitch outputStorage = null;
                    foreach (Storage s in intakeMap.OutputList.Items.Values)
                    {
                        if (s.ReadOnly == false)
                        {
                            outputStorage = new StorageSwitch(s, intakeMap, StorageMode.Output);
                            break; //Ignore any items after the first one
                        }
                    }

                    //Quit if no writable path found
                    if (outputStorage == null)
                    {
                        Console.WriteLine("[ERROR] All intake storage units are marked read only.");
                        return false;
                    }

                    //Process files in intake folder
                    foreach (string filePath in Directory.GetFiles(intakeStorage.Service.Storage.Path))
                    {
                        string filename = Path.GetFileName(filePath);
                        if (filename.StartsWith("~") || filename.StartsWith("^")) continue;

                        IntakeFile(filePath, outputStorage.Service.Storage.Path, intakeMap.OutputList, intakeMap);
                    }

                    foreach (string directory in Directory.GetDirectories(intakeStorage.Service.Storage.Path))
                    {
                        Console.WriteLine("\nProcessing intake folder. " + directory);
                        if (Path.GetFileName(directory).StartsWith("~") || Path.GetFileName(directory).StartsWith("^")) continue;

                        foreach (string filePath in Directory.GetFiles(directory, "*.*", SearchOption.AllDirectories))
                        {
                            string filename = Path.GetFileName(filePath);
                            if (filename.StartsWith("~") || filename.StartsWith("^")) continue;

                            IntakeFile(filePath, outputStorage.Service.Storage.Path, intakeMap.OutputList, intakeMap);
                        }

                        Utilities.CleanDirectory(directory);

                        if (Directory.GetFiles(directory).Length == 0 && Directory.GetDirectories(directory).Length == 0)
                        {
                            Directory.Delete(directory);
                        }
                    }

                    //Rebuild and sync
                    using (Inventory inventory = new Inventory())
                    {
                        await inventory.Rescan(true);
                        await inventory.Sync();
                    }
                }

                return await Task.FromResult(true);
            }
            catch (Exception ex)
            {
                Console.WriteLine("\n[ERROR] Cannot process intake folder. Error: " + ex.Message);
                return await Task.FromResult(false);
            }

        }

        //------------------------------------------------------------------------------------------------------------
        private void IntakeFile(string FilePath, string RepoPath, StorageList StorageList, Map IntakeMap)
        {

            string directoryName = Path.GetDirectoryName(FilePath);
            string relativePath = Path.GetFileName(FilePath);

            //If this file matches regex pattern for a valid object file the process it
            if (IntakeMap.FilterEnabled)
            {
                MatchCollection includeMatches = IntakeMap.Include.Matches(relativePath);
                MatchCollection excludeMatches = IntakeMap.Exclude.Matches(relativePath);
                MatchCollection folderIncludeMatches = IntakeMap.FolderInclude.Matches(directoryName);
                MatchCollection folderExcludeMatches = IntakeMap.FolderExclude.Matches(directoryName);

                //Stop now if we hit any exlusions or did not find a match
                if ((includeMatches.Count == 0 && IntakeMap.Include.Items.Count > 0)
                    || (excludeMatches.Count > 0 && IntakeMap.Exclude.Items.Count > 0)
                    || (folderIncludeMatches.Count == 0 && IntakeMap.FolderInclude.Items.Count > 0)
                    || (folderExcludeMatches.Count > 0 && IntakeMap.FolderExclude.Items.Count > 0))
                {
                    Console.WriteLine("[SKIPPING] {0} (Does not match regex filters", FilePath);
                    return;
                }
            }

            //If filter is enabled, then extract object id
            string objectId = null; 
            if (IntakeMap.FilterEnabled)
            {
                objectId = IntakeMap.Include.FillTemplate(Filter.MatchType.Intake, Filter.TemplateType.ObjectId, null);
            }

            //Check object id
            if (objectId == null || objectId == "")
            {
                Console.WriteLine("[SKIPPING] {0} (Cannot extract object id)", FilePath);
                return;
            }

            //Is ObjectId part of the path, prefix filename with object id
            string outputFilename = Path.GetFileName(FilePath);
            if (Path.GetFileName(FilePath).StartsWith(objectId) == false)
            {
                outputFilename = objectId + "__" + outputFilename;
            }

            bool isFound = false;
            foreach (Storage s in StorageList.Items.Values)
            {
                string storageFilename = Utilities.GetRepoPairTreePath(objectId, s.Path, outputFilename, false);
                string storageDirectory = Path.GetDirectoryName(storageFilename);

                //Look for exact file match
                if (File.Exists(storageFilename))
                {
                    Console.WriteLine("\nFound a matching file: " + storageFilename);
                    isFound = true;
                    break;
                }

                //Look for file in zip folder
                if (Directory.Exists(storageDirectory))
                {
                    foreach (string f in Directory.GetFiles(storageDirectory))
                    {
                        if (f.ToUpper().EndsWith(".ZIP"))
                        {
                            Console.WriteLine("\nFound a zip file. Examining: " + f);
                            using (ZipArchive archive = ZipFile.OpenRead(f))
                            {
                                foreach (ZipArchiveEntry entry in archive.Entries)
                                {
                                    if (entry.Name == Path.GetFileName(storageFilename))
                                    {
                                        Console.WriteLine("\nFound a matching file in the zip: " + storageFilename);
                                        isFound = true;
                                        break;
                                    }
                                }
                            }
                        }
                        if (isFound) break;
                    }
                }
            }

            if (isFound == false)
            {
                string outputPath = null;
                //Move to repo where it will be picked up
                try
                {
                    outputPath = Utilities.GetRepoPairTreePath(objectId, RepoPath, outputFilename, true);
                    File.Move(FilePath, outputPath);
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine("\n" + ex.Message);
                    Console.WriteLine("\t" + FilePath);
                    Console.WriteLine("\t" + outputPath);
                }
            } else
            {
                File.Delete(FilePath);
                Console.WriteLine("\nDeleting Duplicate: " + FilePath);
            }

        }

        #endregion

        public void Dispose()
        {

        }
    }
}
