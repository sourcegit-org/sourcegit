using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public class Config : Command
    {
        public Config(string repository)
        {
            if (string.IsNullOrEmpty(repository))
            {
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }
            else
            {
                WorkingDirectory = repository;
                Context = repository;
                _isLocal = true;
            }
        }

        public Dictionary<string, string> ReadAll()
        {
            Args = "config -l";

            var output = ReadToEnd();
            var rs = new Dictionary<string, string>();
            if (output.IsSuccess)
            {
                var lines = output.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
                foreach (var line in lines)
                {
                    var parts = line.Split('=', 2);
                    if (parts.Length == 2)
                        rs[parts[0]] = parts[1];
                }
            }

            return rs;
        }

        public async Task<Dictionary<string, string>> ReadAllAsync()
        {
            Args = "config -l";

            var output = await ReadToEndAsync().ConfigureAwait(false);
            var rs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (output.IsSuccess)
            {
                var lines = output.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
                foreach (var line in lines)
                {
                    var parts = line.Split('=', 2);
                    if (parts.Length == 2)
                    {
                        var key = parts[0];
                        var value = parts[1];
                        rs[key] = value;
                    }
                }
            }

            return rs;
        }

        public string Get(string key)
        {
            Args = $"config {key}";
            return ReadToEnd().StdOut.Trim();
        }

        public async Task<string> GetAsync(string key)
        {
            Args = $"config {key}";

            var rs = await ReadToEndAsync().ConfigureAwait(false);
            return rs.StdOut.Trim();
        }

        public async Task<bool> SetAsync(string key, string value, bool allowEmpty = false)
        {
            var scope = _scope;

            if (!allowEmpty && string.IsNullOrWhiteSpace(value))
                Args = $"config {scope} --unset {key}";
            else
                Args = $"config {scope} {key} {value.Quoted()}";

            return await ExecAsync().ConfigureAwait(false);
        }

        public async Task<List<string>> GetAllAsync(string key)
        {
            Args = $"config {_scope} --get-all {key}";

            var values = new List<string>();
            var output = await ReadToEndAsync().ConfigureAwait(false);
            if (output.IsSuccess)
            {
                foreach (var line in output.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                    values.Add(line.Trim());
            }

            return values;
        }

        public async Task<bool> ReplaceAllAsync(string key, List<string> values)
        {
            if (values.Count == 0)
            {
                // `--unset-all` exits with a non-zero code when the key is absent, which is not a failure.
                RaiseError = false;
                Args = $"config {_scope} --unset-all {key}";
                await ExecAsync().ConfigureAwait(false);
                RaiseError = true;
                return true;
            }

            // Clearing the key first would leave a window with no refspec at all, and a crash inside it
            // turns every later fetch of the remote into a silent no-op.
            Args = $"config {_scope} --replace-all {key} {values[0].Quoted()}";
            if (!await ExecAsync().ConfigureAwait(false))
                return false;

            for (int i = 1; i < values.Count; i++)
            {
                Args = $"config {_scope} --add {key} {values[i].Quoted()}";
                if (!await ExecAsync().ConfigureAwait(false))
                    return false;
            }

            return true;
        }

        private string _scope => _isLocal ? "--local" : "--global";

        private bool _isLocal = false;
    }
}
