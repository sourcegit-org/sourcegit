namespace SourceGit.Tests
{
    internal static class GitTestCommands
    {
        public static T ForTest<T>(this T command) where T : Commands.Command
        {
            command.Editor = Commands.Command.EditorType.None;
            command.RaiseError = false;
            return command;
        }

        public static string NormalizePath(string path) =>
            System.IO.Path.GetFullPath(path.Trim()).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
    }
}
