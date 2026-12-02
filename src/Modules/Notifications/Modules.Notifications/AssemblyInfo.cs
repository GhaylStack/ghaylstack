using System.Runtime.CompilerServices;
using GhaylStack.Framework.Web.Modules;

[assembly: FshModule(typeof(GhaylStack.Modules.Notifications.NotificationsModule), 750)]
[assembly: InternalsVisibleTo("Notifications.Tests")]
[assembly: InternalsVisibleTo("Integration.Tests")]
