using System.Runtime.CompilerServices;
using GhaylStack.Framework.Web.Modules;

[assembly: GhaylModule(typeof(GhaylStack.Modules.Notifications.NotificationsModule), 750)]
[assembly: InternalsVisibleTo("Notifications.Tests")]
[assembly: InternalsVisibleTo("Integration.Tests")]
