using EbstoreAgent.Services;
using EbstoreShared;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace EbstoreAgent
{
    public class Connect : IDisposable
    {
        private bool disposedValue;

        public Connect()
        {
        }

        //-----------------------------------------------------------------------------------------------------
        public async Task Execute()
        {
            //Process all upload maps
            foreach (Map m in Settings.FileMaps.FindByDirection(MapList.MapDirection.Upload))
            {
                using (EbstoreStorageService broker = new EbstoreStorageService(m, StorageMode.Undefined))
                {
                    await Task.Run(async () =>
                    {
                        // logged in FileSync method
                        await broker.FileSync();
                    });
                }
            }

            //Process all download maps
            foreach (Map m in Settings.FileMaps.FindByDirection(MapList.MapDirection.Download))
            {
                using (EbstoreStorageService broker = new EbstoreStorageService(m, StorageMode.Undefined))
                {
                    await Task.Run(async () =>
                    {
                        // logged in FileSync method
                        await broker.FileSyncBack();
                    });
                }
            }          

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
        // ~Connect()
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
