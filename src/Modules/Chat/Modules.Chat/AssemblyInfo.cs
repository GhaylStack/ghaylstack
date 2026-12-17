using System.Runtime.CompilerServices;
using GhaylStack.Framework.Web.Modules;

[assembly: GhaylModule(typeof(GhaylStack.Modules.Chat.ChatModule), 800)]
[assembly: InternalsVisibleTo("Chat.Tests")]
[assembly: InternalsVisibleTo("Integration.Tests")]
