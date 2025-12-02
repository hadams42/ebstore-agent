using EbstoreShared;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Text;

namespace EbstoreAgent.Services
{
    class SmbStorageService : StorageServiceBase, IStorageService
    {
        private Storage _Storage;
        private Map _Map;
        private StorageMode _StorageMode;

        //-------------------------------------------------------------------------
        public SmbStorageService(Storage Storage, Map Map, StorageMode StorageMode)
        {
            _Storage = Storage;
            _Map = Map;
            _StorageMode = StorageMode;
        }

        //-----------------------------------------------------------------------------------------------------
        StorageMode IStorageService.StorageMode
        {
            get
            {
                return _StorageMode;
            }
        }

        //-------------------------------------------------------------------------
        Storage IStorageService.Storage
        {
            get
            {
                return _Storage;
            }
        }

        //-------------------------------------------------------------------------
        Map IStorageService.Map
        {
            get
            {
                return _Map;
            }
        }

        //-------------------------------------------------------------------------
        string IStorageService.RootPath
        {
            get
            {
                return _Storage.Path;
            }
        }

        //-----------------------------------------------------------------------------------------------------
        public Task<AgentResult> CreateRedirect(ObjectFileBase ObjectFile)
        {
            throw new Exception("Redirects are not supported by the " + _Storage.Service + " storage service.");
        }


        //-------------------------------------------------------------------------
        public async Task<List<ObjectFileBase>> InventoryFiles(bool Recursive, bool GenerateManifest)
        {
            //Remove files from DB that are no longer on drive
            await Task.Run(() => SyncDB());

            //Scan repository and add new files to database
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            fileList = GetFiles(_Storage.Path, Mode.Refresh, fileList, Recursive);

            //Output manifest if requested
            if (GenerateManifest)
            {
                await WriteManifest(_Storage, fileList);
            }

            return fileList;
        }
       
        //-----------------------------------------------------------------------------------
        private List<ObjectFileBase> GetFiles(string BasePath, Mode RebuildMode, List<ObjectFileBase> fileList, bool Recursive)
        {
            Console.WriteLine("[GETFILES] SMB Getting files in folder: {0}", BasePath);

            try
            {
                //var files = Directory.GetFiles(BasePath, "*", Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
                var files = Directory.EnumerateFiles(BasePath, "*", SearchOption.TopDirectoryOnly);

                //Add files that exist in the root of this folder
                ParseFileList(files, RebuildMode, fileList);
                
                //If recursive is true, then process sub folders
                if (Recursive)
                {
                    //List parent folders 
                    var folders = Directory.GetDirectories(BasePath, "*", SearchOption.TopDirectoryOnly);
                    Console.WriteLine("[GETFILES] SMB Found {0} folders in root folder.", folders.Length.ToString());

                    foreach (string f in folders)
                    {
                        string folder = f.Replace("\\", "/");
                        string relativePath = Utilities.GetRelativePath(_Storage.Path, folder, false);
                        string directoryName = Path.GetFileName(folder).Replace("\\", "/");

                        //Apply filter to folder
                        Console.WriteLine("[GETFILES] SMB Testing folder: {0} [{1}]...", relativePath, directoryName);
                        if (ApplyFilters(relativePath, directoryName) == false)
                        {
                            Console.WriteLine("[GETFILES] SMB Skipping folder: {0} [{1}].", relativePath, directoryName);
                            continue;
                        }

                        //Read files from this folder
                        //files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
                        files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories);
                
                        //Parse files from this folder
                        ParseFileList(files, RebuildMode, fileList);
                    }
                }

                Console.WriteLine("[GETFILES] SMB Request Processing List....");

                Console.WriteLine("\r\n  [GETFILES] SMB Saving storage id to DB: {0}...", _Storage.Id);
                Settings.DataAccess.MergeObjectFile(fileList);
                Console.Write("...Done\r\n");

            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
                Console.WriteLine(ex.StackTrace);
                throw ex;
            }

            return fileList;
        }

        //-----------------------------------------------------------------------------------
        private List<ObjectFileBase> ParseFileList(IEnumerable<string> FilesToParse, Mode RebuildMode, List<ObjectFileBase> fileList)
        {
            var fileCount = 0;

            try
            {
                //Read in filter match type
                Filter.MatchType matchType = Filter.MatchType.Intake;

                if (_StorageMode == StorageMode.Output && _Map.OutputFilterEnabled)
                {
                    matchType = Filter.MatchType.Output;
                }

                //Loop through files in this folder
                foreach (string f in FilesToParse)
                {
                    //Read in filename and parse
                    string relativePath = Utilities.GetRelativePath(_Storage.Path, f.Replace("\\", "/"), false);
                    string directoryName = Path.GetDirectoryName(relativePath).Replace("\\", "/");

                    //Apply filters
                    if (ApplyFilters(relativePath, directoryName, matchType) == false)
                    {
                        Console.WriteLine("\r\n  [SKIPPING] {0} {1}: {2}", _StorageMode.ToString(), _Storage.Id, relativePath);
                        System.IO.File.AppendAllText(Settings.SkipLogPath, "[SKIPPING]\t" + DateTime.Now.ToString() + "\tSMB\t" + _Storage.Id + "\t" + _StorageMode.ToString() + "\t" + relativePath + "\tDoes not match filter\r\n");
                        continue;
                    }

                    //Read in file info
                    FileInfo fi = new FileInfo(f);

                    //Create file object 
                    ObjectFileBase of = new ObjectFileBase();
                    of.StorageId = _Storage.Id;
                    of.Filename = f;
                    of.LastWriteTimeUtc = fi.LastWriteTimeUtc;
                    of.Length = fi.Length;
                    of.FileSystemObjectId = relativePath;

                    //If filter is enabled, then extract object id
                    if (_Map.FilterEnabled && matchType == Filter.MatchType.Intake)
                    {
                        of.ObjectId = _Map.Include.FillTemplate(Filter.MatchType.Intake, Filter.TemplateType.ObjectId, of);
                    }
                    else if (_Map.FilterEnabled && matchType == Filter.MatchType.Output)
                    {
                        of.ObjectId = _Map.Include.FillTemplate(Filter.MatchType.Output, Filter.TemplateType.ObjectId, of);
                    }

                    if (of.ObjectId == null)
                    {
                        of.ObjectId = relativePath;
                    }

                    //Hash if requested
                    if (_Storage.MD5Hash)
                    {
                        //If we are doing a full rebuild, hash and save to db
                        if (RebuildMode == Mode.Rebuild)
                        {
                            of.Hash = Utilities.CalculateMD5(f);
                        }
                        //Else if we are doing a quick refresh, only hash if no hash is found in the database
                        else if (RebuildMode == Mode.Refresh)
                        {
                            ObjectFileBase o = Settings.DataAccess.ReadFileByFilename(of.Filename, _Storage.Id);
                            if (o == null || o.Hash == "")
                            {
                                of.Hash = Utilities.CalculateMD5(f);
                            }
                            else
                            {
                                of.Hash = o.Hash;
                            }
                        }
                    }

                    fileList.Add(of);
                    fileCount++;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Processed {0} files before error.", fileCount);
                Console.WriteLine(ex.Message);
                Console.WriteLine(ex.StackTrace);
                throw ex;
            }

            Console.WriteLine("[GETFILES] SMB Found {0} files.", fileCount);

            return fileList;
        }


        //-------------------------------------------------------------------------
        private bool ApplyFilters(string RelativePath, string DirectoryName, Filter.MatchType matchType = Filter.MatchType.Intake)
        {
            //Find matches if enabled
            if (_Map.FilterEnabled)
            {
                
                if (_Map.Include.Items.Count > 0)
                {
                    MatchCollection includeMatches = _Map.Include.Matches(Path.GetFileName(RelativePath), matchType);
                    if (includeMatches.Count == 0)
                    {
                        return false;
                    }
                }
                
                if (_Map.Exclude.Items.Count > 0)
                {
                    MatchCollection excludeMatches = _Map.Exclude.Matches(Path.GetFileName(RelativePath));
                    if (excludeMatches.Count > 0)
                    {
                        return false;
                    }
                }

                if (_Map.FolderInclude.Items.Count > 0)
                {
                    foreach (string subfolder in DirectoryName.Split('/'))
                    {
                        MatchCollection folderIncludeMatches = _Map.FolderInclude.Matches(subfolder, matchType);
                        if (folderIncludeMatches.Count > 0)
                        {
                            return true;
                        }
                    }
                    return false; 
                }

                if (_Map.FolderExclude.Items.Count > 0)
                {
                    foreach (string subfolder in DirectoryName.Split('/'))
                    {
                        MatchCollection folderExcludeMatches = _Map.FolderExclude.Matches(subfolder);
                        if (folderExcludeMatches.Count > 0)
                        {
                            return false;
                        }
                    }
                }

            }

            return true;
        }

        //-------------------------------------------------------------------------
        private void SyncDB()
        {
            Console.WriteLine("\r\n  [SYNCDB] Clearing storage id: {0}", _Storage.Id);
            Settings.DataAccess.DeleteObjectFiles(_Storage.Id);
        }

        ////-------------------------------------------------------------------------
        //private void SyncDB()
        //{
        //    Console.WriteLine("\r\n  [SYNCDB] Starting DB Sync for: {0}...", _Storage.Id);

        //    //Read database and remove missing files
        //    List<ObjectFileBase> fileList = Settings.DataAccess.ReadFileListByPath(_Storage.Path, _Storage.Id);
        //    int i = 0;
        //    foreach (ObjectFileBase objectFile in fileList)
        //    {
        //        i++;

        //        try
        //        {
        //            bool removeFile = false;
        //            if (File.Exists(objectFile.Filename))
        //            {
        //                FileInfo fi = new FileInfo(objectFile.Filename);
        //                if (fi.Length != objectFile.Length || Math.Abs((fi.LastWriteTimeUtc - objectFile.LastWriteTimeUtc).TotalSeconds) > 2)
        //                {
        //                    removeFile = true;
        //                }
        //            }
        //            else
        //            {
        //                removeFile = true;
        //            }

        //            if (removeFile == true)
        //            {
        //                Settings.DataAccess.DeleteObjectFile(objectFile.Filename, _Storage.Id);
        //            }
        //        }
        //        catch (Exception ex)
        //        {
        //            Console.WriteLine("Error comparing file: " + objectFile.Filename + " " + ex.Message);
        //        }
        //    }
        //    Console.Write("Done");
        //}

        //-----------------------------------------------------------------------------------
        private enum Mode
        {
            Refresh,
            Rebuild
        }

        //-----------------------------------------------------------------------------------
        public async Task<AgentResult> DownloadFile(string FileSystemObjectId, string InputFilename, string OutputFilename, bool MoveFile)
        {
            AgentResult result = new AgentResult();

            if (Settings.WhatIf)
            {
                result.Success = true;
                Console.WriteLine("[WHATIF] DownloadFile INPUT: {0} OUTPUT: {1} MOVE: {2}", InputFilename, OutputFilename, MoveFile);
                return result;
            }

            string filePath = Path.Combine(_Storage.Path, InputFilename);

            Directory.CreateDirectory(Path.GetDirectoryName(OutputFilename));

            await Task.Run(() => 
                File.Copy(filePath, OutputFilename)
            );

            if (MoveFile == true && _Storage.ReadOnly == false)
            {
                await Task.Run(() =>
                    File.Delete(filePath)
                );

            }

            result.ReturnValue = OutputFilename;

            return result;
        }

        //-----------------------------------------------------------------------------------
        public async Task<AgentResult> CopyFile(string InputFilename, string OutputFilename, bool MoveFile)
        {
            AgentResult result = new AgentResult();

            if (Settings.WhatIf)
            {
                result.Success = true;
                Console.WriteLine("[WHATIF] CopyFile INPUT: {0} OUTPUT: {1} MOVE: {2}", InputFilename, OutputFilename, MoveFile);
                return result;
            }

            string outputFilePath = Path.Combine(_Storage.Path, OutputFilename);
            Directory.CreateDirectory(Path.GetDirectoryName(outputFilePath));

            if (File.Exists(outputFilePath))
            {
                await Task.Run(() =>
                    File.Delete(outputFilePath)
                );
            }

            if (MoveFile == true && _Storage.ReadOnly == false)
            {
                await Task.Run(() =>
                    File.Move(InputFilename, outputFilePath)
                );
            }
            else
            {
                await Task.Run(() =>
                    File.Copy(InputFilename, outputFilePath)
                );
            }

            return result;
        }

        //-----------------------------------------------------------------------------------
        public async Task<AgentResult> DeleteFile(string FileSystemObjectId, string Filename)
        {
            AgentResult result = new AgentResult();

            if (Settings.WhatIf)
            {
                result.Success = true;
                Console.WriteLine("[WHATIF] DeleteFile OBJECTID: {0} FILE: {1}", FileSystemObjectId, Filename);
                return result;
            }

            if (_Storage.ReadOnly == true)
            {
                result.Success = false;
                result.ReturnValue = "Storage is marked as read-only.";
                return result;
            }

            string filePath = Path.Combine(_Storage.Path, Filename);

            await Task.Run(() =>
                File.Delete(filePath)
            );

            //Remove empty directories
            var files = Directory.GetFiles(Path.GetDirectoryName(filePath), "*", SearchOption.AllDirectories);
            if (files == null || files.Length == 0)
            {
                await Task.Run(() =>
                    Directory.Delete(Path.GetDirectoryName(filePath))
                );
            } 

            return result;
        }

        //-----------------------------------------------------------------------------------
        public async Task<AgentResult> UploadFileAsync(string InputFilename, string OutputFilename, bool MoveFile)
        {
            AgentResult result = new AgentResult();

            if (Settings.WhatIf)
            {
                result.Success = true;
                Console.WriteLine("[WHATIF] UploadFileAsync INPUT: {0} OUTPUT: {1} MOVE: {2}", InputFilename, OutputFilename, MoveFile);
                return result;
            }

            if (_Storage.ReadOnly == true)
            {
                result.Success = false;
                result.ReturnValue = "Storage is marked as read-only.";
                return result;
            }

            string outputPath = Path.Combine(_Storage.Path, OutputFilename);
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));

            if (MoveFile)
            {
                await Task.Run(() =>
                    File.Move(InputFilename, outputPath)
                );
            }
            else
            {
                await Task.Run(() =>
                    File.Copy(InputFilename, outputPath)
                );
            }

            return result;
        }

        //-----------------------------------------------------------------------------------
        public AgentResult UploadFile(string InputFilename, string OutputFilename, bool MoveFile)
        {
            var task = Task.Run(async () => await UploadFileAsync(InputFilename, OutputFilename, MoveFile));
            return task.Result;
        }



    }
}
