using BedrockLauncher.Classes;
using PostSharp.Patterns.Model;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BedrockLauncher.ViewModels
{
    [NotifyPropertyChanged(ExcludeExplicitProperties = Constants.Debugging.ExcludeExplicitProperties)]
    public class EditProfileContainerViewModel
    {
        public string ProfileName { get; set; } = string.Empty;
        public string ProfileDirectory { get; set; } = string.Empty;
        public string ProfileImage { get; set; } = string.Empty;
        public string ProfileUUID { get; set; } = Guid.NewGuid().ToString();
        public string ProfileAccountId { get; set; } = string.Empty;
        public ObservableCollection<BLAccount> Accounts { get; set; } = new ObservableCollection<BLAccount>();
    }
}
