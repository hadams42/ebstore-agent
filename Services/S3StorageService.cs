using Amazon;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using EbstoreShared;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace EbstoreAgent.Services
{
    class S3StorageService : StorageServiceBase, IStorageService
    {
        private Storage _Storage;
        private Map _Map;
        private StorageMode _StorageMode;
        private AmazonS3Config _S3Config;

        //-----------------------------------------------------------------------------------------------------
        public S3StorageService(Storage Storage, Map Map, StorageMode StorageMode, bool IsWasabi)
        {
            _Storage = Storage;
            _Map = Map;
            _StorageMode = StorageMode;
            if (IsWasabi)
            {
                _S3Config = new AmazonS3Config { ServiceURL = "https://s3.wasabisys.com" };
            }
            else
            {
                _S3Config = new AmazonS3Config { RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(_Storage.Region) };
            }

            if (Settings.S3ProxyHost != "" && Settings.S3ProxyPort != 0)
            {
                _S3Config.ProxyHost = Settings.S3ProxyHost;
                _S3Config.ProxyPort = Settings.S3ProxyPort;
            }
        }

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
                return _Storage;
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

        //----------------------------------------------------------------------------------------------------------
        public string RootPath
        {
            get
            {
                if (_Storage.Path != null && _Storage.Path != "" && _Storage.Path.Contains("/"))
                {
                    return _Storage.Path.Replace(BucketName + "/", "");
                }
                else
                {
                    return null;
                }
            }
        }

        //-----------------------------------------------------------------------------------------------------
        private string BucketName
        {
            get
            {
                if (_Storage.Path != null && _Storage.Path != "")
                {
                    return _Storage.Path.Split("/")[0];
                }
                else
                {
                    return null;
                }
            }
        }


        //----------------------------------------------------------------------------------------------------------
        public async Task<List<ObjectFileBase>> InventoryFiles(bool Recursive, bool GenerateManifest)
        {
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            try
            {
                using (AmazonS3Client s3Client = new AmazonS3Client(_Storage.Credentials, _Storage.Secret, _S3Config))
                {
                    //Read in list of files
                    fileList = await GetFiles(fileList, s3Client, Recursive);

                    //Sync DB
                    await Task.Run(() => SyncDB(fileList));
                }

                //Output manifest if requested
                if (GenerateManifest)
                {
                    await WriteManifest(_Storage, fileList);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Cannot inventory S3 files. {0} | {1}", ex.Message, ex.StackTrace);
            }

            return fileList;
        }

        //-------------------------------------------------------------------------
        private void SyncDB(List<ObjectFileBase> FileList)
        {
            try
            {
                Console.WriteLine("\r\n  [SYNCDB] Saving storage id: {0}", _Storage.Id);
                Settings.DataAccess.DeleteObjectFiles(_Storage.Id);
                Settings.DataAccess.MergeObjectFile(FileList);
                Console.Write("...Done\r\n");
            }
            catch (Exception ex)
            {
                Console.WriteLine("[ERROR] Cannot SyncDB for S3 files. {0} | {1}", ex.Message, ex.StackTrace);
            }
        }

        //-----------------------------------------------------------------------------------------------------
        private async Task<List<ObjectFileBase>> GetFiles(List<ObjectFileBase> FileList, AmazonS3Client S3Client, bool Recursive)
        {
            try
            {
                //Read in filter match type
                Filter.MatchType matchType = Filter.MatchType.Intake;
                if (_StorageMode == StorageMode.Output && _Map.OutputFilterEnabled)
                {
                    matchType = Filter.MatchType.Output;
                }

                //Create list objects request
                ListObjectsRequest request = new ListObjectsRequest
                {
                    BucketName = this.BucketName,
                    Prefix = this.RootPath
                };

                //Get list of objects from s3
                do
                {
                    Console.WriteLine("[GETFILES] S3 Request Start....");
                    ListObjectsResponse response = await S3Client.ListObjectsAsync(request);
                    Console.WriteLine("[GETFILES] S3 Request Processing List....");

                    ////Only folders
                    //IEnumerable<S3Object> folders = response.S3Objects.Where(x =>
                    //    x.Key.EndsWith(@"/") && x.Size == 0);

                    //Only files
                    IEnumerable<S3Object> files = response.S3Objects.Where(x =>
                        x.Key.EndsWith(@"/") == false && (x.Size != 0 || _Storage.ObjectType == ObjectType.Redirect));

                    //Add to file list
                    foreach (S3Object f in files)
                    {

                        string relativePath = null;
                        if (this.RootPath != null && this.RootPath != "")
                        {
                            relativePath = f.Key.Substring(this.RootPath.Length + 1);
                        }
                        else
                        {
                            relativePath = f.Key;
                        }

                        string directoryName = Path.GetDirectoryName(relativePath).Replace("\\", "/");

                        //Find matches if enabled
                        if (_Map.FilterEnabled)
                        {
                            MatchCollection includeMatches = _Map.Include.Matches(Path.GetFileName(relativePath), matchType);
                            MatchCollection excludeMatches = _Map.Exclude.Matches(Path.GetFileName(relativePath));

                            MatchCollection folderIncludeMatches = null;
                            foreach (string subfolder in directoryName.Split('/'))
                            {
                                folderIncludeMatches = _Map.FolderInclude.Matches(subfolder, matchType);
                                if (folderIncludeMatches.Count > 0) break;
                            }

                            MatchCollection folderExcludeMatches = null;
                            foreach (string subfolder in directoryName.Split('/'))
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
                                Console.WriteLine("[SKIPPING] {0} {1}: {2}", _StorageMode.ToString(), _Storage.Id, f.Key);
                                System.IO.File.AppendAllText(Settings.SkipLogPath, "[SKIPPING]\t" + DateTime.Now.ToString() + "\tS3\t" + _Storage.Id + "\t" + _StorageMode.ToString() + "\t" + f.Key + "\tDoes not match filter\r\n");
                                continue;
                            }
                        }

                        //Read in file details
                        ObjectFileBase of = new ObjectFileBase();
                        of.Filename = f.Key;
                        of.FileSystemObjectId = f.Key;
                        of.ETag = f.ETag.Replace("\"", "");
                        of.Length = f.Size;
                        of.StorageId = _Storage.Id;
                        of.Url = GetUrl(f);

                        //var o = await S3Client.GetObjectMetadataAsync(request.BucketName, f.Key);
                        //long fileDate = Utilities.GetLongValue(o.Metadata["x-amz-meta-lastwritetimeutc"]);
                        //long fileDate2 = Utilities.GetLongValue(o.Metadata["lastwritetimeutc"]);

                        //if (fileDate > 0)
                        //{
                        //    of.LastWriteTimeUtc = DateTime.FromFileTimeUtc(fileDate);
                        //}
                        //else if (fileDate2 > 0)
                        //{
                        //    of.LastWriteTimeUtc = DateTime.FromFileTimeUtc(fileDate);
                        //}
                        //else
                        //{
                        //    of.LastWriteTimeUtc = f.LastModified;
                        //}

                        //Hash if requested
                        if (_Storage.MD5Hash)
                        {
                            if (f.ETag.Contains("-"))
                            {
                                of.Hash = f.ETag.Replace("\"", "");
                            }
                            else
                            {
                                of.Hash = await GetMd5HashS3(f);
                            }
                        }
                        else
                        {
                            of.Hash = null;
                        }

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

                        Console.Write("*");

                        //Add to list
                        FileList.Add(of);
                    }

                    // If the response is truncated, we'll make another request and pull the next batch of keys
                    if (response.IsTruncated)
                    {
                        request.Marker = response.NextMarker;
                    }
                    else
                    {
                        request = null;
                    }
                } while (request != null);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[ERROR] Cannot read file list. {0} | {1}", ex.Message, ex.StackTrace);
            }

            return FileList;
        }

        //-----------------------------------------------------------------------------------------------------
        private async Task<string> GetMd5HashS3(S3Object f)
        {
            //Download to temp
            string tempFilename = Path.Combine(Settings.TempPath, Path.GetRandomFileName() + ".tmp");
            await DownloadFile(f.Key, "", tempFilename, false);

            //Calculate hash
            string hash = Utilities.CalculateMD5(tempFilename);

            //Cleanup temp
            File.Delete(tempFilename);

            return hash;
        }

        //-----------------------------------------------------------------------------------------------------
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

            try
            {
                using (AmazonS3Client s3Client = new AmazonS3Client(_Storage.Credentials, _Storage.Secret, _S3Config))
                {
                    try
                    {
                        var r = new DeleteObjectRequest
                        {
                            BucketName = BucketName,
                            Key = FileSystemObjectId
                        };

                        await s3Client.DeleteObjectAsync(r);
                    }
                    catch (AmazonS3Exception e)
                    {
                        Console.WriteLine("Error encountered on server. Message:'{0}' when deleting an object", e.Message);
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine("Unknown encountered on server. Message:'{0}' when deleting an object", e.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Cannot delete file from S3: " + FileSystemObjectId + ". {0} | {1}");
            }

            return result;
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<AgentResult> DownloadFile(string FileSystemObjectId, string InputFilename, string OutputFilename, bool MoveFile)
        {
            AgentResult result = new AgentResult();

            if (Settings.WhatIf)
            {
                result.Success = true;
                Console.WriteLine("[WHATIF] DownloadFile FileSystemObjectId: {0} INPUT: {1} OUTPUT: {2} MOVE: {3} ", FileSystemObjectId, InputFilename, OutputFilename, MoveFile.ToString());
                return result;
            }

            try
            {

                using (AmazonS3Client s3Client = new AmazonS3Client(_Storage.Credentials, _Storage.Secret, _S3Config))
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(OutputFilename));

                        //var fileTransferUtility = new TransferUtility(s3Client);
                        //await fileTransferUtility.DownloadAsync(OutputFilename, _Storage.Path, FileSystemObjectId);

                        var request = new GetObjectRequest
                        {
                            BucketName = BucketName,
                            Key = FileSystemObjectId
                        };

                        using (var response = await s3Client.GetObjectAsync(request))
                        {
                            response.WriteObjectProgressEvent += Response_WriteObjectProgressEvent;
                            string lastWriteTimeUtcTicks = response.Metadata["x-amz-meta-lastwritetimeutc"];
                            await response.WriteResponseStreamToFileAsync(OutputFilename, false, new System.Threading.CancellationToken());
                            
                            if (lastWriteTimeUtcTicks != null)
                            {
                                DateTime lastWriteTimeUtc = DateTime.FromFileTimeUtc(Utilities.GetLongValue(lastWriteTimeUtcTicks));
                                System.IO.File.SetLastWriteTimeUtc(OutputFilename, lastWriteTimeUtc);
                            }
                        }
                    }
                    catch (AmazonS3Exception e)
                    {
                        Console.WriteLine("Error encountered on server. Message:'{0}' when writing an object", e.Message);
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine("Unknown encountered on server. Message:'{0}' when writing an object", e.Message);
                    }
                }

                if (MoveFile == true && _Storage.ReadOnly == false)
                {
                    await DeleteFile(FileSystemObjectId, InputFilename);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[ERROR] Cannot download file {0}. {1} | {2}", FileSystemObjectId, ex.Message, ex.StackTrace);
            }

            result.ReturnValue = OutputFilename;

            return result;
        }

        //-----------------------------------------------------------------------------------------------------
        private static void Response_WriteObjectProgressEvent(object sender, WriteObjectProgressArgs e)
        {
            Console.WriteLine("Downloaded: {0} / {1} ({2})", e.TransferredBytes, e.TotalBytes, e.Key);
        }

        //-----------------------------------------------------------------------------------------------------
        public AgentResult UploadFile(string InputFilename, string OutputFilename, bool MoveFile)
        {
            AgentResult result = new AgentResult();

            if (Settings.WhatIf)
            {
                result.Success = true;
                Console.WriteLine("[WHATIF] UploadFile INPUT: {0} OUTPUT: {1} MOVE: {2} ", InputFilename, OutputFilename, MoveFile.ToString());
                return result;
            }

            if (_Storage.ReadOnly == true)
            {
                result.Success = false;
                result.ReturnValue = "Storage is marked as read-only.";
                return result;
            }

            try
            {
                using (AmazonS3Client s3Client = new AmazonS3Client(_Storage.Credentials, _Storage.Secret, _S3Config))
                {
                    try
                    {
                        FileInfo fi = new FileInfo(InputFilename);
                        long fileSize = fi.Length;

                        if (IsTextFileEmpty(InputFilename))
                        {
                            result.Success = true;
                            result.ReturnValue = "Skipping zero byte file";
                            return result;
                        }

                        long partSize = Utilities.GetLongValue(Math.Ceiling(fi.Length / 9999m));

                        long maxBitsPerSecond = long.MaxValue;
                        if (Settings.BandwidthThrottleMbs > 0)
                        {
                            maxBitsPerSecond = 1024 * 1024 * (long)Math.Floor(Settings.BandwidthThrottleMbs*100)/100;
                        }

                        FileStream inputStream = new FileStream(InputFilename, FileMode.Open, FileAccess.Read, FileShare.Read);
                        Stream throttledInputStream = new ThrottledStream(inputStream, maxBitsPerSecond);

                        var fileTransferUtility = new TransferUtility(s3Client);
                        var uploadRequest =
                            new TransferUtilityUploadRequest
                            {
                                BucketName = BucketName,
                                InputStream = throttledInputStream,
                                //FilePath = InputFilename, 
                                Key = CalculateKey(OutputFilename.Replace("\\", "/")),
                                PartSize = Settings.S3ChunkSize > 0 ? partSize > Settings.S3ChunkSize ? partSize : Settings.S3ChunkSize : 10 * 1024 * 1024,
                                
                            };

                        uploadRequest.Metadata.Add("x-amz-meta-lastwritetimeutc", fi.LastWriteTimeUtc.ToFileTimeUtc().ToString());
                        uploadRequest.UploadProgressEvent += new EventHandler<UploadProgressArgs>(UploadProgress);

                        //fileTransferUtility.UploadAsync(uploadRequest);
                        fileTransferUtility.Upload(uploadRequest);

                        inputStream.Close();


                        if (MoveFile)
                        {
                            File.Delete(InputFilename);
                        }

                    }
                    catch (AmazonS3Exception e)
                    {
                        Console.WriteLine("[ERROR] S3 error on server. Message:'{0}' when uploading an object. Error: ", e.Message);
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine("[ERROR] Unknown error on server. Message:'{0}' when uploading an object. Error: ", e.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[ERROR] Cannot upload file {0}. {1} | {2}", InputFilename, ex.Message, ex.StackTrace);
            }

            return result;
        }

        //-----------------------------------------------------------------------------------------------------
        private bool IsTextFileEmpty(string fileName)
        {
            var info = new FileInfo(fileName);
            if (info.Length == 0)
                return true;

            // only if your use case can involve files with 1 or a few bytes of content.
            if (info.Length < 6)
            {
                var content = File.ReadAllText(fileName);
                return content.Length == 0;
            }
            return false;
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<AgentResult> UploadFileAsync(string InputFilename, string OutputFilename, bool MoveFile)
        {
            var task = await Task.Run(() =>
                UploadFile(InputFilename, OutputFilename, MoveFile)
            );

            return task;
        }

        //-----------------------------------------------------------------------------------------------------
        private void UploadProgress(object sender, UploadProgressArgs e)
        {
            //if (e.PercentDone == 100)
            //{
            Console.WriteLine("\r\nS3 Uploaded {0}: {1}/{2} {3}", e.FilePath, e.TransferredBytes, e.TotalBytes, e.PercentDone);
            //}
            //else
            //{
            //    string msg = e.PercentDone.ToString();
            //    Console.Write(msg);
            //    Console.Write(new String('\b', msg.Length));
            //}
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<AgentResult> CreateRedirect(ObjectFileBase ObjectFile)
        {
            AgentResult result = new AgentResult();

            if (Settings.WhatIf)
            {
                result.Success = true;
                Console.WriteLine("[WHATIF] CreateRedirect INPUT: {0}", ObjectFile);
                return result;
            }


            if (_Storage.ReadOnly == true)
            {
                result.Success = false;
                result.ReturnValue = "Storage is marked as read-only.";
                return result;
            }

            try
            {

                using (AmazonS3Client s3Client = new AmazonS3Client(_Storage.Credentials, _Storage.Secret, _S3Config))
                {
                    try
                    {
                        PutObjectRequest request = new PutObjectRequest
                        {
                            BucketName = BucketName,
                            Key = CalculateKey(ObjectFile.Filename.Replace("\\", "/")),
                            ContentBody = null,

                        };

                        string mimeType = null;
                        if (_Map.ContentDisposition == ContentDisposition.Attachment)
                        {
                            mimeType = "application/octet-stream";
                        }
                        else
                        {
                            mimeType = Utilities.GetMimeType(ObjectFile.Url);
                        }

                        request.ContentType = mimeType;

                        request.WebsiteRedirectLocation = ObjectFile.Url;

                        await s3Client.PutObjectAsync(request);

                        Console.WriteLine("Created redirect from {0} to {1} of type {2}", ObjectFile.Filename, ObjectFile.Url, mimeType);
                    }
                    catch (AmazonS3Exception e)
                    {
                        Console.WriteLine("Error encountered on server. Message:'{0}' when writing an object", e.Message);
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine("Unknown encountered on server. Message:'{0}' when writing an object", e.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[ERROR] Cannot create redirect file {0}. {1} | {2}", ObjectFile.FileSystemObjectId, ex.Message, ex.StackTrace);
            }

            return result;
        }

        //-----------------------------------------------------------------------------------------------------
        private string GetUrl(S3Object S3Object)
        {
            string url = _Storage.UrlTemplate;
            string key = null;
            if (RootPath != null && RootPath != "")
            {
                key = S3Object.Key.Replace(RootPath + "/", "");
            }
            else
            {
                key = S3Object.Key;
            }

            url = url.Replace("{BucketName}", BucketName);
            url = url.Replace("{Key}", key);
            return url;
        }

        //-----------------------------------------------------------------------------------------------------
        private string CalculateKey(string Filename)
        {
            if (RootPath != null && RootPath != "")
            {
                return RootPath + "/" + Filename.Replace("\\", "/");
            }
            else
            {
                return Filename.Replace("\\", "/");
            }
        }


    }
}
