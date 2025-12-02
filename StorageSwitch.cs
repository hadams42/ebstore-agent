using EbstoreAgent.Services;
using System;
using System.Collections.Generic;
using System.Text;

namespace EbstoreAgent
{
    class StorageSwitch : IDisposable
    {
        private bool disposedValue;

        public IStorageService Service;

        public StorageSwitch(Storage storage, Map map, StorageMode storageMode)
        {
            switch (storage.Service)
            {
                case ServiceType.GoogleDrive:
                    Service = new GoogleDriveStorageService(storage, map, storageMode);
                    break;
                case ServiceType.Wasabi:
                    Service = new S3StorageService(storage, map, storageMode, true);
                    break;
                case ServiceType.AmazonS3:
                    Service = new S3StorageService(storage, map, storageMode, false);
                    break;
                case ServiceType.SMB:
                    Service = new SmbStorageService(storage, map, storageMode);
                    break;
                case ServiceType.YouTube:
                    Service = new YouTubeStorageService(storage, map, storageMode);
                    break;
                case ServiceType.Ebstore:
                    Service = new EbstoreStorageService(map, storageMode);
                    break;
                case ServiceType.HTMLToMods:
                    Service = new HtmlScraperService(storage, map, storageMode);
                    break;
                    //case ServiceType.TextFile:
                    //    Service = new TextFileService(map, storageMode);
                    //    break;
            }
        }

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
        // ~ServiceSwitch()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }

        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

    

    }

}
