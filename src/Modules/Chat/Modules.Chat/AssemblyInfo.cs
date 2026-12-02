using System.Runtime.CompilerServices;
using GhaylStack.Framework.Web.Modules;

[assembly: FshModule(typeof(GhaylStack.Modules.Chat.ChatModule), 800)]
[assembly: InternalsVisibleTo("Chat.Tests")]
[assembly: InternalsVisibleTo("Integration.Tests")]
