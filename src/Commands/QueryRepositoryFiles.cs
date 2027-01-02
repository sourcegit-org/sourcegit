using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    /// <summary>
    ///     Lists every path git can see in a working copy: tracked files (index) plus untracked
    ///     ones, with ignored paths filtered out by --exclude-standard. That is exactly the
    ///     set the project tree should show, and it is why build output covered by .gitignore
    ///     never shows up in the file layer.
    ///
    ///     Paths are printed as-is because CreateGitStartInfo already passes core.quotepath=off,
    ///     so non-ASCII names come back readable instead of as octal escapes.
    /// </summary>
    public class QueryRepositoryFiles : Command
    {
        public QueryRepositoryFiles(string repo)
        {
            WorkingDirectory = repo;
            Context = repo;
            Args = "ls-files -c -o --exclude-standard";
        }

        public async Task<List<string>> GetPathsAsync()
        {
            var paths = new List<string>();

            var result = await ReadToEndAsync().ConfigureAwait(false);
            if (!result.IsSuccess)
                return paths;

            foreach (var line in result.StdOut.Split('\n'))
            {
                var path = line.TrimEnd('\r');
                if (path.Length > 0)
                    paths.Add(path);
            }

            return paths;
        }
    }
}
