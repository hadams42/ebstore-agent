using EbstoreHtmlScraper;
using EbstoreShared;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace EbstoreAgent.Services
{
    class HtmlScraperService : StorageServiceBase, IStorageService
    {

        private Storage _Storage;
        private Map _Map;
        private StorageMode _StorageMode;

        //-------------------------------------------------------------------------
        public HtmlScraperService(Storage Storage, Map Map, StorageMode StorageMode)
        {
            _Storage = Storage;
            _Map = Map;
            _StorageMode = StorageMode;
        }

        //--------------------------------------------------------------------------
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

        string IStorageService.RootPath
        {
            get
            {
                return _Storage.Path;
            }
        }

        public Task<AgentResult> CreateRedirect(ObjectFileBase ObjectFile)
        {
            throw new Exception("Redirects are not supported by the " + _Storage.Service + " storage service.");
        }

        public Task<AgentResult> DeleteFile(string FileSystemObjectId, string Filename)
        {
            throw new Exception("Deleting is not supported by the " + _Storage.Service + " storage service.");
        }

        public Task<AgentResult> DownloadFile(string FileSystemObjectId, string InputFilename, string OutputFilename, bool MoveFile)
        {
            throw new Exception("Downloads are not supported by the " + _Storage.Service + " storage service.");
        }

        #region Inventory Scan

        public async Task<List<ObjectFileBase>> InventoryFiles(bool Recursive, bool GenerateManifest)
        {
            // return empty list 
            return new List<ObjectFileBase>();
        }

        public async Task<AgentResult> UploadFileAsync(string InputFilename, string OutputFilename, bool MoveFile)
        {
            // read html, extract metadata to sql

            AgentResult result = new AgentResult();

            // should never be read only, but just in case
            if (_Storage.ReadOnly == true)
            {
                result.Success = false;
                result.ReturnValue = "Storage is marked as read-only.";
                return result;
            }

            // scrape and save to ModsDev
            int exitCode = HtmlLoader.SaveToMods(InputFilename);

            if (exitCode == 0)
            {
                result.Success = true;
                if (MoveFile) File.Delete(InputFilename);
            }

            return result;
        }

        AgentResult IStorageService.UploadFile(string InputFilename, string OutputFilename, bool MoveFile)
        {
            throw new NotImplementedException();
        }

        #endregion

    }
}
