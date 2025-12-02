using EbstoreShared;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Download;
using Google.Apis.Drive.v3;
using Google.Apis.Drive.v3.Data;
using Google.Apis.Services;
using Google.Apis.Util.Store;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EbstoreAgent.Services
{
    class StorageServiceBase
    {
        //----------------------------------------------------------------------------------------------------------
        public async Task WriteManifest(Storage Storage, List<ObjectFileBase> FileList)
        {
            Console.WriteLine("\r\n  [MANIFEST] Saving manifest for storage id: {0}...", Storage.Id);

            string manifestFile = Path.Combine(Settings.ManifestsPath, Storage.Id + ".json");

            using (FileStream fs = System.IO.File.Create(manifestFile))
            {
                await JsonSerializer.SerializeAsync(fs, FileList, options: new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
            }
            Console.WriteLine("\r\n  [MANIFEST] Done.");

        }
    }
}
