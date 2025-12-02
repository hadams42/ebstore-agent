using EbstoreShared;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Google.Apis.YouTube.v3;
using Google.Apis.Services;
using Google.Apis.Auth.OAuth2;
using System.IO;
using System.Threading;
using Google.Apis.Util.Store;
using Google.Apis.YouTube.v3.Data;

using static Google.Apis.YouTube.v3.VideosResource;
using Google.Apis.Upload;
using System.Text.RegularExpressions;

namespace EbstoreAgent.Services
{
    class YouTubeStorageService : StorageServiceBase, IStorageService
    {
        private Storage _Storage;
        private Map _Map;
        private StorageMode _StorageMode;
        
        //-----------------------------------------------------------------------------------------------------
        public YouTubeStorageService(Storage Storage, Map Map, StorageMode StorageMode)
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
                return "";
            }
        }

        //----------------------------------------------------------------------------------------------------------
        private UserCredential _Credentials = null;
        private string _ApplicationName = "ebstore-agent-sync";
        private void InitCredentials()
        {
            string[] Scopes = new[] { 
                YouTubeService.Scope.YoutubeUpload,
                YouTubeService.Scope.Youtubepartner,
                YouTubeService.Scope.YoutubepartnerChannelAudit
                //YouTubeService.Scope.YoutubeUpload
            };

            using (var stream = new FileStream(_Storage.Credentials, FileMode.Open, FileAccess.Read))
            {
                // The file token.json stores the user's access and refresh tokens, and is created
                // automatically when the authorization flow completes for the first time.
                string credPath = "youtube_token.json";
                _Credentials = GoogleWebAuthorizationBroker.AuthorizeAsync(
                    GoogleClientSecrets.Load(stream).Secrets,
                    Scopes,
                    "user",
                    CancellationToken.None,
                    new FileDataStore(credPath, true)).Result;
            }
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<List<ObjectFileBase>> InventoryFiles(bool Recursive, bool GenerateManifest)
        {
            // output
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            if (_Credentials == null) InitCredentials();

            //Read files from YouTube and sync db
            using (YouTubeService youTubeService = new YouTubeService(new BaseClientService.Initializer()
            { 
                HttpClientInitializer = _Credentials,
                ApplicationName = _ApplicationName,
            }))
            {
                fileList = GetFiles(_Storage.Path, youTubeService);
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

        //----------------------------------------------------------------------------------------------------------
        private List<ObjectFileBase> GetFiles(string ChannelId, YouTubeService YouTubeService)
        {
            List<ObjectFileBase> FileList = new List<ObjectFileBase>();

            //Read in filter match type
            Filter.MatchType matchType = Filter.MatchType.Intake;
            if (_StorageMode == StorageMode.Output && _Map.OutputFilterEnabled)
            {
                matchType = Filter.MatchType.Output;
            }

            // get the "Uploads" playlist Id for the channel
            // the "Uploads" playlist includes ALL videos in the channel
            var channelListRequest = YouTubeService.Channels.List("contentDetails");
            channelListRequest.Id = ChannelId;
            var channelListResponse = channelListRequest.ExecuteAsync().Result;
            string playlistId = "";
            if (channelListResponse.Items.Count > 0)
            {
                playlistId = channelListResponse.Items[0].ContentDetails.RelatedPlaylists.Uploads;
            }

            //loop through playlistItems (videos) and get metadata ("snippet")
            int pageNumber = 0;
            var nextPageToken = "";
            while (nextPageToken != null)
            {
                pageNumber++;
                // setup the video list request
                var videoRequest = YouTubeService.PlaylistItems.List("snippet");
                videoRequest.PlaylistId = playlistId;
                videoRequest.MaxResults = 100;
                PlaylistItemListResponse pageVideoList = videoRequest.ExecuteAsync().Result;

                //Loop through list
                if (pageVideoList.Items != null && pageVideoList.Items.Count > 0)
                {
                    foreach (PlaylistItem video in pageVideoList.Items)
                    {
                        //Find matches if enabled
                        if (_Map.FilterEnabled)
                        {
                            MatchCollection includeMatches = _Map.Include.Matches(video.Snippet.Title, matchType);
                            MatchCollection excludeMatches = _Map.Exclude.Matches(video.Snippet.Title);

                            //Stop now if we hit any exlusions or did not find a match
                            if ((includeMatches.Count == 0 && _Map.Include.Items.Count > 0)
                                || (excludeMatches.Count > 0 && _Map.Exclude.Items.Count > 0))
                            {
                                Console.WriteLine("[SKIPPING] {0}: {1}", _Storage.Id, video.Snippet.Title);
                                System.IO.File.AppendAllText(Settings.SkipLogPath, "[SKIPPING]\t" + DateTime.Now.ToString() + "\tS3\t" + _Storage.Id + "\t" + video.Snippet.Title + "\tDoes not match filter\r\n");
                                continue;
                            }
                        }


                        ObjectFileBase of = new ObjectFileBase();
                        of.StorageId = _Storage.Id;
                        of.Filename = video.Snippet.Title;
                        //of.LastWriteTimeUtc = Utilities.GetDateTimeValue(video.Snippet);
                        of.Length = 0;
                        of.Hash = video.ETag;
                        of.FileSystemObjectId = video.Snippet.Title;
                        of.Url = GetUrl(video);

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
                            of.ObjectId = video.Id;
                        }


                        Console.WriteLine("  {0}: {1} -> {2} ({3} bytes)", _Storage.Id, of.Filename, of.ObjectId, "no video file length");

                        FileList.Add(of);
                    }
                }

                // null is returned when there are no more pages
                nextPageToken = pageVideoList.NextPageToken;
            }

            return FileList;
        }

        //-------------------------------------------------------------------------
        private void SyncDB(List<ObjectFileBase> FileList)
        {
            Settings.DataAccess.DeleteObjectFiles(_Storage.Id);

            foreach (ObjectFileBase of in FileList)
            {
                Settings.DataAccess.MergeObjectFile(of);
            }
        }

        //-----------------------------------------------------------------------------------------------------
        private string GetUrl(PlaylistItem video)
        {
            string url = _Storage.UrlTemplate;
            url = url.Replace("{VideoId}", video.Id);
            return url;
        }

        //-----------------------------------------------------------------------------------------------------
        public Task<AgentResult> DownloadFile(string FileSystemObjectId, string InputFilename, string OutputFilename, bool MoveFile)
        {
            // YouTube does not allow downloads
            throw new NotImplementedException();
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task<AgentResult> UploadFileAsync(string InputFilename, string OutputFilename, bool MoveFile)
        {
            AgentResult result = new AgentResult();

            if (_Storage.ReadOnly == true)
            {
                result.Success = false;
                result.ReturnValue = "Storage is marked as read-only.";
                return result;
            }

           var youtubeService = new YouTubeService(new BaseClientService.Initializer()
            {
                HttpClientInitializer = _Credentials,
                ApplicationName = _ApplicationName
            });

            var video = new Video();
            video.Snippet = new VideoSnippet();
            video.Snippet.Title = Path.GetFileName(OutputFilename);
            //video.Snippet.Description = "Default Video Description";
            //video.Snippet.Tags = new string[] { "tag1", "tag2" };
            //video.Snippet.CategoryId = "22"; // See https://developers.google.com/youtube/v3/docs/videoCategories/list
            video.Status = new VideoStatus();
            video.Status.PrivacyStatus = "private";
            var filePath = InputFilename;

            using (var fileStream = new FileStream(filePath, FileMode.Open))
            {
                var videosInsertRequest = youtubeService.Videos.Insert(video, "snippet,status", fileStream, "video/*");
                videosInsertRequest.ProgressChanged += videosInsertRequest_ProgressChanged;
                videosInsertRequest.ResponseReceived += videosInsertRequest_ResponseReceived;

                await videosInsertRequest.UploadAsync();
            }

            return result;
        }

        void videosInsertRequest_ProgressChanged(IUploadProgress progress)
        {
            switch (progress.Status)
            {
                case UploadStatus.Uploading:
                    Console.WriteLine("{0} bytes sent.", progress.BytesSent);
                    break;

                case UploadStatus.Failed:
                    Console.WriteLine("An error prevented the upload from completing.\n{0}", progress.Exception);
                    break;
            }
        }

        void videosInsertRequest_ResponseReceived(Video video)
        {
            Console.WriteLine("Video id '{0}' was successfully uploaded.", video.Id);
        }

        //-----------------------------------------------------------------------------------------------------
        public Task<AgentResult> DeleteFile(string FileSystemObjectId, string Filename)
        {
            throw new NotImplementedException("Deletion of files is not implemented for Google Drive due to FileSystemObjectId issues.");
        }

        //-----------------------------------------------------------------------------------------------------
        public Task<AgentResult> CreateRedirect(ObjectFileBase ObjectFile)
        {
            throw new Exception("Redirects are not supported by the " + _Storage.Service + " storage service.");
        }

        public AgentResult UploadFile(string InputFilename, string OutputFilename, bool MoveFile)
        {
            throw new NotImplementedException();
        }
    }
   

    ///// <summary>
    ///// YouTube Data API v3 sample: retrieve my uploads.
    ///// Relies on the Google APIs Client Library for .NET, v1.7.0 or higher.
    ///// See https://developers.google.com/api-client-library/dotnet/get_started
    ///// </summary>
    //public class MyUploads
    //{
    //    //[STAThread]
    //    //static void Main(string[] args)
    //    public static void GetMyUploads()
    //    {
    //        Console.WriteLine("YouTube Data API: My Uploads");
    //        Console.WriteLine("============================");

    //        try
    //        {
    //            new MyUploads().Run().Wait();
    //        }
    //        catch (AggregateException ex)
    //        {
    //            foreach (var e in ex.InnerExceptions)
    //            {
    //                Console.WriteLine("Error: " + e.Message);
    //            }
    //        }

    //        //Console.WriteLine("Press any key to continue...");
    //        //Console.ReadKey();
    //    }

    //    //private async Task Run()
    //    //{
    //    //    UserCredential credential;
    //    //    using (var stream = new FileStream("client_secrets.json", FileMode.Open, FileAccess.Read))
    //    //    {
    //    //        credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
    //    //            GoogleClientSecrets.Load(stream).Secrets,
    //    //            // This OAuth 2.0 access scope allows for read-only access to the authenticated 
    //    //            // user's account, but not other types of account access.
    //    //            new[] { YouTubeService.Scope.YoutubeReadonly },
    //    //            "user",
    //    //            CancellationToken.None,
    //    //            new FileDataStore(this.GetType().ToString())
    //    //        );
    //    //    }

    //    //    var youtubeService = new YouTubeService(new BaseClientService.Initializer()
    //    //    {
    //    //        HttpClientInitializer = credential,
    //    //        ApplicationName = this.GetType().ToString()
    //    //    });

    //    //    var channelsListRequest = youtubeService.Channels.List("contentDetails");
    //    //    channelsListRequest.Mine = true;

    //    //    // Retrieve the contentDetails part of the channel resource for the authenticated user's channel.
    //    //    var channelsListResponse = await channelsListRequest.ExecuteAsync();

    //    //    foreach (var channel in channelsListResponse.Items)
    //    //    {
    //    //        // From the API response, extract the playlist ID that identifies the list
    //    //        // of videos uploaded to the authenticated user's channel.
    //    //        var uploadsListId = channel.ContentDetails.RelatedPlaylists.Uploads;

    //    //        Console.WriteLine("Videos in list {0}", uploadsListId);

    //    //        var nextPageToken = "";
    //    //        while (nextPageToken != null)
    //    //        {
    //    //            var playlistItemsListRequest = youtubeService.PlaylistItems.List("snippet");
    //    //            playlistItemsListRequest.PlaylistId = uploadsListId;
    //    //            playlistItemsListRequest.MaxResults = 50;
    //    //            playlistItemsListRequest.PageToken = nextPageToken;

    //    //            // Retrieve the list of videos uploaded to the authenticated user's channel.
    //    //            var playlistItemsListResponse = await playlistItemsListRequest.ExecuteAsync();

    //    //            foreach (var playlistItem in playlistItemsListResponse.Items)
    //    //            {
    //    //                // Print information about each video.
    //    //                Console.WriteLine("{0} ({1})", playlistItem.Snippet.Title, playlistItem.Snippet.ResourceId.VideoId);
    //    //            }

    //    //            nextPageToken = playlistItemsListResponse.NextPageToken;
    //    //        }
    //    //    }
    //    //}

    //}

}
