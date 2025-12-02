using EbstoreShared;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace EbstoreAgent
{
    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public class FilterList
    {

        public Dictionary<string, Filter> Items = new Dictionary<string, Filter>();
        public FilterType Type { get; set; }
        public enum FilterType {  Include, Exclude, FolderInclude, FolderExclude, Undefined }

        //-----------------------------------------------------------------------------
        public FilterList(FilterType FilterType)
        {
            this.Type = FilterType;
        }

        //-----------------------------------------------------------------------------
        public FilterList(List<Dictionary<string, object>> FilterSettings)
        {
            foreach (Dictionary<string, object> i in FilterSettings)
            {
                try
                {
                    Filter f = new Filter();

                    f.Id = TryGet(i, "id") != null ? Utilities.GetStringValue(TryGet(i, "id").Value).ToLower() : null;
                    f.IntakeFilter = new RegExFilter(TryGet(i, "regex_filter") != null ? Utilities.GetStringValue(TryGet(i, "regex_filter").Value) : null);
                    f.OutputFilter = new RegExFilter(TryGet(i, "output_regex_filter") != null ? Utilities.GetStringValue(TryGet(i, "output_regex_filter").Value) : null);

                    f.IntakeObjectIdTemplate = TryGet(i, "regex_objectid_template") != null ? Utilities.GetStringValue(TryGet(i, "regex_objectid_template").Value) : null;
                    f.OutputObjectIdTemplate = TryGet(i, "output_regex_objectid_template") != null ? Utilities.GetStringValue(TryGet(i, "output_regex_objectid_template").Value) : null;
                    f.OutputPathTemplate= TryGet(i, "output_regex_path_template") != null ? Utilities.GetStringValue(TryGet(i, "output_regex_path_template").Value) : null;

                    //Add to list
                    Items[f.Id] = f;
                } 
                catch (Exception ex)
                {
                    throw new Exception("[ERROR] Configuration error in filter section. " + ex.Message, ex);
                }
            }
        }

        //-----------------------------------------------------------------------------
        private List<string> SettingStringList(ConfigurationSection Section)
        {
            List<string> list = new List<string>();

            try
            {
                var children = Section.GetChildren(); 
                foreach (ConfigurationSection child in children)
                {
                    list.Add(child.Value);
                }
                return list;
            }
            catch
            {
                return list;
            }
        }

        //-----------------------------------------------------------------------------
        private ConfigurationSection TryGet(Dictionary<string, object> Dict, string Key)
        {
            try
            {
                if (Dict.ContainsKey(Key))
                {
                    return (ConfigurationSection)Dict[Key];
                }
                else
                {
                    return null;
                }
            }
            catch
            {
                return null;
            }
        }

        //-----------------------------------------------------------------------------
        public Filter FindById(string FilterId)
        {
            if (Items.ContainsKey(FilterId))
            {
                return Items[FilterId];
            }
            else
            {
                Console.WriteLine("[WARNING] Filter {0} not found.", FilterId);
                return null;
            }
        }

        //-----------------------------------------------------------------------------
        public FilterList FindByIds(List<string> FilterIdList, FilterType Type)
        {
            FilterList list = new FilterList(Type);

            foreach (string id in FilterIdList)
            {
                Filter s = FindById(id);
                if (s != null)
                {
                    list.Items.Add(id, s);
                }
            }
            return list;
        }

        //-----------------------------------------------------------------------------
        private MatchCollection _IntakeMatches = null;
        private string _MatchingIntakeFilterId = null;
        private MatchCollection IntakeMatches(string MatchString)
        {
            _IntakeMatches = null;
            _MatchingIntakeFilterId = null;

            foreach (Filter f in Items.Values)
            {
                MatchCollection m = f.IntakeFilter.Matches(MatchString);
                if (m.Count > 0)
                {
                    _MatchingIntakeFilterId = f.Id;
                    _IntakeMatches = m;
                    break;
                }
            }

            if (_IntakeMatches == null)
            {
                _IntakeMatches = new Regex(@"foo").Matches("bar");
            }

            return _IntakeMatches;
        }

        //-----------------------------------------------------------------------------
        private MatchCollection _OutputMatches = null;
        private string _MatchingOutputFilterId = null;
        private MatchCollection OutputMatches(string MatchString)
        {
            _OutputMatches = null;
            _MatchingOutputFilterId = null;

            foreach (Filter f in Items.Values)
            {
                MatchCollection m = f.OutputFilter.Matches(MatchString);
                if (m.Count > 0)
                {
                    _MatchingOutputFilterId = f.Id;
                    _OutputMatches = m;
                    break;
                }
            }

            if (_OutputMatches == null)
            {
                _OutputMatches = new Regex(@"foo").Matches("bar");
            }

            return _OutputMatches;
        }

        //-----------------------------------------------------------------------------
        public MatchCollection Matches(string MatchString)
        {
            return Matches(MatchString, Filter.MatchType.Intake);
        }

        //-----------------------------------------------------------------------------
        public MatchCollection Matches(string MatchString, Filter.MatchType matchType)
        {
            try
            {
                switch (matchType)
                {
                    case Filter.MatchType.Intake:
                        return IntakeMatches(MatchString);
                    case Filter.MatchType.Output:
                        return OutputMatches(MatchString);
                }

                return new Regex(@"foo").Matches("bar");
            }
            catch (Exception ex)
            {
                throw new Exception("Invalid regular expression.");
            }
        }

        //------------------------------------------------------------------------------------------------------------
        public string FillTemplate(Filter.MatchType matchType, Filter.TemplateType templateType, ObjectFileBase ObjectFile)
        {
            if (matchType == Filter.MatchType.Output)
            {
                if (_OutputMatches != null && _OutputMatches.Count != 0)
                {
                    return this.Items[_MatchingOutputFilterId].FillTemplate(_OutputMatches[0], matchType, ObjectFile, templateType);
                }
                else
                {
                    return null;
                }
            }
            else
            {
                if (_IntakeMatches != null && _IntakeMatches.Count != 0)
                {
                    return this.Items[_MatchingIntakeFilterId].FillTemplate(_IntakeMatches[0], matchType, ObjectFile, templateType);
                }
                else
                {
                    return null;
                }
            }

        }


    }

    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public class Filter
    {
        public Filter() { }

        public string Id { get; set; }

        public RegExFilter IntakeFilter { get; set; }
        public RegExFilter OutputFilter { get; set; }

        public string IntakeObjectIdTemplate { get; set; }
        public string OutputObjectIdTemplate { get; set; }
        public string OutputPathTemplate { get; set; }

        //------------------------------------------------------------------------------------------------------------
        public string FillTemplate(Match RegexMatch, MatchType matchType, ObjectFileBase ObjectFile, TemplateType templateType = TemplateType.ObjectId)
        {
            string template;

            //Load correct template
            if (matchType == MatchType.Output)
            {
                if (templateType == TemplateType.Path)
                {
                    template = OutputPathTemplate;
                }
                else
                {
                    template = OutputObjectIdTemplate;
                }
            }
            else
            {
                if (templateType == TemplateType.Path)
                {
                    template = OutputPathTemplate;
                }
                else
                {
                    template = IntakeObjectIdTemplate;
                }
            }

            //Fill template
            if (template != null && ObjectFile != null)
            {
                //Fill in hash if requested
                template = template.Replace("{hash}", ObjectFile.Hash);

                //Fill in regex groups
                foreach (Group group in RegexMatch.Groups)
                {
                    template = template.Replace("{" + group.Name + "}", group.Value);
                }
            }

            return template;
        }

        //------------------------------------------------------------------------------------------------------------
        public enum MatchType
        {
            Intake, Output
        }

        //------------------------------------------------------------------------------------------------------------
        public enum TemplateType
        {
            ObjectId, Path
        }


    }

    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public class RegExFilter
    {
        //------------------------------------------------------------------------------------------------------------
        public RegExFilter(string RegExString)
        {
            this.RegExString = RegExString;
        }

        //------------------------------------------------------------------------------------------------------------
        public string RegExString { get; set; }

        //------------------------------------------------------------------------------------------------------------
        private Regex _RegExFilterRx = null;
        public Regex RegExFilterRx
        {
            get
            {
                if (_RegExFilterRx == null && RegExString != null)
                {
                    _RegExFilterRx = new Regex(RegExString, RegexOptions.Compiled | RegexOptions.IgnoreCase);
                }

                return _RegExFilterRx;
            }
        }

        //------------------------------------------------------------------------------------------------------------
        private MatchCollection _Matches = null;
        private string _MatcheString = null;
        public MatchCollection Matches(string MatchString)
        {
            if (MatchString != null && RegExFilterRx != null && (_MatcheString != MatchString || _Matches == null))
            {
                _Matches = RegExFilterRx.Matches(MatchString);
            }
            
            return _Matches;
        }

    }


}
