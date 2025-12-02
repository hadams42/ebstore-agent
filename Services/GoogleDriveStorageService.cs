using EbstoreShared;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Download;
using Google.Apis.Drive.v3;
using Google.Apis.Drive.v3.Data;
using Google.Apis.Services;
using Google.Apis.Util.Store;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EbstoreAgent.Services
{
    class GoogleDriveStorageService : StorageServiceBase, IStorageService
    {
        private Storage _Storage;
        private Map _Map;
        private StorageMode _StorageMode;
        const string _FolderFilterTemplate = "mimeType = 'application/vnd.google-apps.folder' and '{ParentFolder}' in parents and trashed=false";
        const string _FileFilterTemplate = "mimeType != 'application/vnd.google-apps.folder' and '{ParentFolder}' in parents and trashed=false";

        //----------------------------------------------------------------------------------------------------------
        public GoogleDriveStorageService(Storage Storage, Map Map, StorageMode StorageMode)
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

        //----------------------------------------------------------------------------------------------------------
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

        //----------------------------------------------------------------------------------------------------------
        public string RootPath
        {
            get
            {
                return null;
            }
        }

        //----------------------------------------------------------------------------------------------------------
        private UserCredential _Credentials = null;
        private string _ApplicationName = "EbstoreAgent";
        private void InitCredentials()
        {
            string[] Scopes = { DriveService.Scope.DriveReadonly };

            using (var stream = new FileStream(_Storage.Credentials, FileMode.Open, FileAccess.Read))
            {
                // The file token.json stores the user's access and refresh tokens, and is created
                // automatically when the authorization flow completes for the first time.
                string credPath = "gdrive_token.json";
                _Credentials = GoogleWebAuthorizationBroker.AuthorizeAsync(
                    GoogleClientSecrets.Load(stream).Secrets,
                    Scopes,
                    "user",
                    CancellationToken.None,
                    new FileDataStore(credPath, true)).Result;
            }
        }

        //----------------------------------------------------------------------------------------------------------
        public async Task<List<ObjectFileBase>> InventoryFiles(bool Recursive, bool GenerateManifest)
        {
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            if (_Credentials == null) InitCredentials();

            //Read files from drive and sync db
            using (DriveService driveService = new DriveService(new BaseClientService.Initializer()
            {
                HttpClientInitializer = _Credentials,
                ApplicationName = _ApplicationName,
            }))
            {
                fileList = GetFiles(fileList, driveService, Recursive, _Storage.Path);
                await Task.Run(() => SyncDB(fileList));
            }

            //Output manifest if requested
            if (GenerateManifest)
            {
                await WriteManifest(_Storage, fileList);
            }

            //Return list of files
            return fileList;
        }

        //-------------------------------------------------------------------------
        private void SyncDB(List<ObjectFileBase> FileList)
        {
            Console.WriteLine("\r\n  [SYNCDB] Saving storage id: {0}", _Storage.Id);
            Settings.DataAccess.DeleteObjectFiles(_Storage.Id);
            Settings.DataAccess.MergeObjectFile(FileList);
        }

        //-----------------------------------------------------------------------------------------------------
        private string GetUrl(Google.Apis.Drive.v3.Data.File DriveFile)
        {
            string url = _Storage.UrlTemplate;
            url = url.Replace("{DriveFileId}", DriveFile.Id);
            return url;
        }

        //----------------------------------------------------------------------------------------------------------
        private List<ObjectFileBase> GetFiles(List<ObjectFileBase> FileList, DriveService DriveService, bool Recursive, string CurrentFolderId, string CurrentFolderName = "")
        {
            string folderFilter = Recursive ? _FolderFilterTemplate.Replace("{ParentFolder}", CurrentFolderId) : null;
            string fileFilter = _FileFilterTemplate.Replace("{ParentFolder}", CurrentFolderId);

            if (CurrentFolderName != "" && CurrentFolderName != null)
            {
                CurrentFolderName = CurrentFolderName + "/";
            }

            //Read in filter match type
            Filter.MatchType matchType = Filter.MatchType.Intake;
            if (_StorageMode == StorageMode.Output && _Map.OutputFilterEnabled)
            {
                matchType = Filter.MatchType.Output;
            }

            // Read in files
            FilesResource.ListRequest fileRequest = DriveService.Files.List();
            fileRequest.PageSize = 100;
            fileRequest.Fields = "nextPageToken, files(id, name, modifiedTime, size, md5Checksum)";
            fileRequest.Q = fileFilter;

            bool endOfList = false;
            int pageNumber = 0;
            while (endOfList == false)
            {
                pageNumber++;

                // List page of files
                FileList pageFileList = fileRequest.Execute();
                Console.WriteLine("  Folder: {0} Page: {1} Files: {2}", CurrentFolderName, pageNumber, pageFileList.Files.Count);

                //Loop through list
                if (pageFileList.Files != null && pageFileList.Files.Count > 0)
                {
                    foreach (Google.Apis.Drive.v3.Data.File file in pageFileList.Files)
                    {
                        string fileAndPath = CurrentFolderName + file.Name;

                        //Find matches if enabled                       
                        if (_Map.FilterEnabled)
                        {
                            MatchCollection includeMatches = _Map.Include.Matches(fileAndPath, matchType);
                            MatchCollection excludeMatches = _Map.Exclude.Matches(fileAndPath);

                            MatchCollection folderIncludeMatches = null;
                            foreach (string subfolder in CurrentFolderName.Split('/'))
                            {
                                folderIncludeMatches = _Map.FolderInclude.Matches(subfolder, matchType);
                                if (folderIncludeMatches.Count > 0) break;
                            }

                            MatchCollection folderExcludeMatches = null;
                            foreach (string subfolder in CurrentFolderName.Split('/'))
                            {
                                folderExcludeMatches = _Map.FolderExclude.Matches(subfolder);
                                if (folderExcludeMatches.Count > 0) break;
                            }

                            //Stop now if we hit any exlusions or did not find a match
                            if ((includeMatches.Count == 0 && _Map.Include.Items.Count > 0)
                                || (excludeMatches.Count > 0 && _Map.Exclude.Items.Count > 0)
                                || (folderIncludeMatches.Count == 0 && _Map.FolderInclude.Items.Count > 0)
                                || (folderExcludeMatches.Count > 0 && _Map.FolderExclude.Items.Count > 0))
                            {
                                Console.WriteLine("[SKIPPING] {0} {1}: {2}", _StorageMode.ToString(),  _Storage.Id, fileAndPath);
                                System.IO.File.AppendAllText(Settings.SkipLogPath, "[SKIPPING]\t" + DateTime.Now.ToString() + "\tGoogle Drive\t" + _Storage.Id + "\t" + _StorageMode.ToString() +  "\t" + fileAndPath + "\tDoes not match filter\r\n");
                                continue;
                            }
                        }

                        ObjectFileBase of = new ObjectFileBase();
                        of.StorageId = _Storage.Id;
                        of.Filename = fileAndPath;
                        of.LastWriteTimeUtc = Utilities.GetDateTimeValue(file.ModifiedTime);
                        of.Length = file.Size;
                        of.Hash = file.Md5Checksum;
                        of.FileSystemObjectId = file.Id;
                        of.Url = GetUrl(file);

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
                            of.ObjectId = file.Name;
                        }

                        Settings.DataAccess.MergeObjectFile(of);

                        Console.WriteLine("  {0}: {1} -> {2} ({3} bytes)", _Storage.Id, of.Filename, of.ObjectId, of.Length);

                        FileList.Add(of);

                    }
                }

                if (pageFileList.NextPageToken == null)
                {
                    endOfList = true;
                }
                else
                {
                    fileRequest.PageToken = pageFileList.NextPageToken;
                }
            }


            // Read in folders
            FilesResource.ListRequest folderRequest = DriveService.Files.List();
            folderRequest.PageSize = 100;
            folderRequest.Fields = "nextPageToken, files(id, name, modifiedTime, size, md5Checksum)";
            folderRequest.Q = folderFilter;

            endOfList = false;
            pageNumber = 0;
            while (endOfList == false)
            {
                pageNumber++;

                // List page of folders
                FileList pageFileList = folderRequest.Execute();
                Console.WriteLine("  Folder: {0} Page: {1} Folders: {2}", CurrentFolderName, pageNumber, pageFileList.Files.Count);

                //Loop through list
                if (pageFileList.Files != null && pageFileList.Files.Count > 0)
                {
                    foreach (var file in pageFileList.Files)
                    {
                        FileList = GetFiles(FileList, DriveService, Recursive, file.Id, CurrentFolderName + file.Name);
                    }
                }

                if (pageFileList.NextPageToken == null)
                {
                    endOfList = true;
                }
                else
                {
                    folderRequest.PageToken = pageFileList.NextPageToken;
                }
            }

            return FileList;

        }

        //----------------------------------------------------------------------------------------------------------
        public async Task<AgentResult> DownloadFile(string FileSystemObjectId, string InputFilename, string OutputFilename, bool MoveFile)
        {
            AgentResult result = new AgentResult();

            if (_Credentials == null) InitCredentials();

            if (Settings.WhatIf)
            {
                result.Success = true;
                Console.WriteLine("[WHATIF] DownloadFile INPUT: {0} OUTPUT: {1} MOVE: {2}", InputFilename, OutputFilename, MoveFile.ToString());
                return result;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(OutputFilename));

            //System.IO.File.WriteAllText(OutputFilename, "x");

            using (var fileStream = new System.IO.FileStream(OutputFilename, FileMode.Create, FileAccess.Write))
            {
                // Create Drive API service.
                using (var service = new DriveService(new BaseClientService.Initializer()
                {
                    HttpClientInitializer = _Credentials,
                    ApplicationName = _ApplicationName,
                }))
                {
                    IDownloadProgress dlProgress = service.Files.Get(FileSystemObjectId).DownloadWithStatus(fileStream);

                    if (MoveFile == true && _Storage.ReadOnly == false)
                    {
                        service.Files.Delete(FileSystemObjectId);
                    }
                }
            }

            result.ReturnValue = OutputFilename;

            return result;
        }

        //----------------------------------------------------------------------------------------------------------
        public async Task<AgentResult> UploadFileAsync(string InputFilename, string OutputFilename, bool MoveFile)
        {
            AgentResult result = new AgentResult();

            if (Settings.WhatIf)
            {
                result.Success = true;
                Console.WriteLine("[WHATIF] UploadFile INPUT: {0} OUTPUT: {1} MOVE: {2}", InputFilename, OutputFilename, MoveFile.ToString());
                return result;
            }


            if (_Storage.ReadOnly == true)
            {
                result.Success = false;
                result.ReturnValue = "Storage is marked as read-only.";
                return result;
            }

            throw new NotImplementedException();
        }

        //----------------------------------------------------------------------------------------------------------
        public async Task<AgentResult> DeleteFile(string FileSystemObjectId, string Filename)
        {
            AgentResult result = new AgentResult();

            if (Settings.WhatIf)
            {
                result.Success = true;
                Console.WriteLine("[WHATIF] DeleteFile FileSystemObjectId: {0} Filename: {1}", FileSystemObjectId, Filename);
                return result;
            }

            if (_Storage.ReadOnly == true)
            {
                result.Success = false;
                result.ReturnValue = "Storage is marked as read-only.";
                return result;
            }

            throw new NotImplementedException("Deletion of files is not implemented for Google Drive due to FileSystemObjectId issues.");

            //if (_Credentials == null) InitCredentials();

            //// Create Drive API service.
            //using (var service = new DriveService(new BaseClientService.Initializer()
            //{
            //    HttpClientInitializer = _Credentials,
            //    ApplicationName = _ApplicationName,
            //}))
            //{
            //    service.Files.Delete(FileSystemObjectId);
            //}

            //return result;
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<AgentResult> CreateRedirect(ObjectFileBase ObjectFile)
        {
            AgentResult result = new AgentResult();

            if (_Storage.ReadOnly == true)
            {
                result.Success = false;
                result.ReturnValue = "Storage is marked as read-only.";
                return result;
            }

            throw new Exception("Redirects are not supported by the " + _Storage.Service + " storage service.");
        }

        AgentResult IStorageService.UploadFile(string InputFilename, string OutputFilename, bool MoveFile)
        {
            throw new NotImplementedException();
        }
    }
}
