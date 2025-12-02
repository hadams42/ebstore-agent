using EbstoreShared;
using Microsoft.AspNetCore.StaticFiles;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;

namespace EbstoreAgent
{
    class Utilities : EbstoreShared.Utilities
    {


        #region Script Utilities

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public class ScriptResult
        {
            public string OutputJsonPath { get; set; }

            public ScriptOutput ScriptOutput = new ScriptOutput();
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public class ScriptOutput
        {

            [JsonProperty(("debug_trace"))]
            public string DebugTrace { get; set; }

            [JsonProperty("stdOut")]
            public string StdOut { get; set; }

            [JsonProperty("message")]
            public string Message { get; set; }

            [JsonProperty("success")]
            public bool Success { get; set; }

            [JsonProperty("version")]
            public string Version { get; set; }

            [JsonProperty("output_filename")]
            public string OutputFilename { get; set; }

            public ScriptOutput()
            {
                DebugTrace = "";
                Message = "";
                Success = false;
            }

            public void Load(string JsonPath)
            {
                if (File.Exists(JsonPath))
                {
                    var json = File.ReadAllText(JsonPath);
                    var c = JsonConvert.DeserializeObject<ScriptOutput>(json);

                    DebugTrace = c.DebugTrace;
                    Message = c.Message;
                    Success = c.Success;
                    Version = c.Version;
                    OutputFilename = c.OutputFilename;

                }
            }
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        private class ScriptParameter
        {
            [JsonProperty("name")]
            public string Name { get; set; }

            [JsonProperty("value")]
            public string Value { get; set; }
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        private class ScriptParameters
        {
            [JsonProperty("parameters")]
            public List<ScriptParameter> Parameters = new List<ScriptParameter>();

            public void Save(string JsonPath)
            {
                string json = JsonConvert.SerializeObject(this, Formatting.Indented);
                File.WriteAllText(JsonPath, json);
            }
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public static ScriptResult RunPythonScript(string ScriptFilename, dynamic Parameters)
        {
            //Init script output 
            ScriptResult scriptResult = new ScriptResult();
            scriptResult.ScriptOutput.Success = true;

            string parameterFile = null;

            //Prepare parameters for running script
            try
            {
                //Verify script 
                if (File.Exists(Path.Combine(Settings.ScriptPath, ScriptFilename)) == false) {
                    Console.WriteLine("Skipping missing script: " + ScriptFilename);
                }

                Console.WriteLine("Running script: " + ScriptFilename);

                string temporaryFilename = Utilities.GetTempFilename();

                Type t = Parameters.GetType();
                PropertyInfo[] args = t.GetProperties();

                ScriptParameters parameters = new ScriptParameters();

                //Read in supplied parameters
                foreach (var arg in args)
                {
                    ScriptParameter param = new ScriptParameter();
                    param.Name = Utilities.GetStringValue(arg.Name);
                    param.Value = Utilities.GetStringValue(arg.GetValue(Parameters, null));

                    parameters.Parameters.Add(param);
                }

                //Ensure parameter subfolder exists
                string parameterFolder = Path.Combine(Settings.TempPath, "Params");
                if (!Directory.Exists(parameterFolder))
                {
                    Directory.CreateDirectory(parameterFolder);
                }

                //Create output json filename
                scriptResult.OutputJsonPath = Path.Combine(parameterFolder, temporaryFilename + "__out__" + ScriptFilename + ".json");

                //Save output json filename to object
                ScriptParameter scriptResultParam = new ScriptParameter();
                scriptResultParam.Name = "output_json_path";
                scriptResultParam.Value = scriptResult.OutputJsonPath;
                parameters.Parameters.Add(scriptResultParam);

                //Create parameter filename
                parameterFile = Path.Combine(parameterFolder, temporaryFilename + "__in__" + ScriptFilename + ".json");

                //Save parameters to file
                parameters.Save(parameterFile);
                Console.WriteLine("Saved parameters to json file: " + parameterFile);
            }
            catch (Exception ex)
            {
                Console.WriteLine("Error prepping script: " + ScriptFilename + " Error: " + ex.Message);
                scriptResult.ScriptOutput.Success = false;
                scriptResult.ScriptOutput.Message = ex.Message;
                scriptResult.ScriptOutput.DebugTrace = ex.StackTrace;
                return scriptResult;
            }

            //Run script
            try
            {
                Process p = new Process();
                p.StartInfo.RedirectStandardError = true;
                p.StartInfo.FileName = Settings.PythonExecutablePath;
                p.StartInfo.RedirectStandardOutput = true;
                p.StartInfo.UseShellExecute = false;
                p.StartInfo.WorkingDirectory = Settings.ScriptPath;
                p.StartInfo.Arguments = Path.Combine(Settings.ScriptPath, ScriptFilename) + " " + parameterFile;
                p.Start();

                StreamReader s = p.StandardOutput;
                StreamReader e = p.StandardError;
                string stdOut = Utilities.GetStringValue(s.ReadToEnd()).Trim();
                string errOut = Utilities.GetStringValue(e.ReadToEnd()).Trim();

                p.WaitForExit();

                if (stdOut != "")
                {
                    Console.WriteLine("Script StdOut: " + stdOut);
                    scriptResult.ScriptOutput.Success = true;
                    scriptResult.ScriptOutput.StdOut = stdOut;
                }

                if (errOut != "")
                {
                    Console.WriteLine("Script ErrOut: " + errOut);
                    scriptResult.ScriptOutput.Success = false;
                    scriptResult.ScriptOutput.Message = errOut;
                }

            }
            catch (Exception ex)
            {
                Console.WriteLine("Error running script: " + ScriptFilename + " Error: " + ex.Message);
                scriptResult.ScriptOutput.Success = false;
                scriptResult.ScriptOutput.Message += ex.Message;
                scriptResult.ScriptOutput.DebugTrace += ex.StackTrace;
                return scriptResult;
            }

            //Parse and return script results file 
            scriptResult.ScriptOutput.Load(scriptResult.OutputJsonPath);

            Utilities.DeleteFile(parameterFile);

            return scriptResult;
        }

        #endregion


        #region String Utilities

        //------------------------------------------------------------------------------------------------------------
        public static string TransformCase(string s, AlphaCase TransformCase)
        {
            switch (TransformCase)
            {
                case AlphaCase.Upper:
                    return GetStringValue(s).ToUpper();
                case AlphaCase.Lower:
                    return GetStringValue(s).ToLower();
            }

            return s;
        }

        #endregion

        #region File Utilities

        //-----------------------------------------------------------------------------------------------------
        public static string GetRelativePath(string RootPath, string Filename, bool IgnorePath)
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
        public static void FakeShadowCopy(string IntakeFilename, string OutputFilename)
        {

            Process p = new Process();

            p.StartInfo.UseShellExecute = false;
            p.StartInfo.RedirectStandardOutput = true;
            p.StartInfo.FileName = "cmd.exe";
            p.StartInfo.Arguments = "/C copy \"" + IntakeFilename + "\" \"" + OutputFilename + "\"";
            p.Start();
            Console.WriteLine(p.StandardOutput.ReadToEnd());
            p.WaitForExit();
            p.Close();
        }

        //-----------------------------------------------------------------------------------------------------
        public static string GetMimeType(string fileName)
        {
            var provider = new FileExtensionContentTypeProvider();
            string contentType;
            if (!provider.TryGetContentType(fileName, out contentType))
            {
                contentType = "application/octet-stream";
            }
            return contentType;
        }

        #endregion
    }


    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public enum AlphaCase
    {
        Upper, Lower, Undefined
    }


}
