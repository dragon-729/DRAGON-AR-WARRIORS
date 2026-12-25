using System.IO;
using System.Xml;
using UnityEditor.Android;

namespace DAW.EditorTools
{
    /// <summary>Adds the permissions friend mode and vibration need to the generated Android manifest.</summary>
    public class AndroidPermissions : IPostGenerateGradleAndroidProject
    {
        static readonly string[] Needed =
        {
            "android.permission.INTERNET", "android.permission.ACCESS_NETWORK_STATE", "android.permission.ACCESS_WIFI_STATE",
            "android.permission.CHANGE_WIFI_MULTICAST_STATE", "android.permission.VIBRATE", "android.permission.CAMERA"
        };

        public int callbackOrder => 10;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            const string android = "http://schemas.android.com/apk/res/android";
            var file = Path.Combine(path, "src/main/AndroidManifest.xml");
            var document = new XmlDocument();
            document.Load(file);
            var root = document.DocumentElement;
            foreach (var permission in Needed)
            {
                bool present = false;
                foreach (XmlNode node in root.GetElementsByTagName("uses-permission"))
                    present |= node is XmlElement e && e.GetAttribute("name", android) == permission;
                if (present) continue;
                var element = document.CreateElement("uses-permission");
                element.SetAttribute("name", android, permission);
                root.AppendChild(element);
            }
            document.Save(file);
        }
    }
}
