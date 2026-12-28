using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using SourceGit.ViewModels;

internal static class Program
{
    private const int BlockLimitMs = 1500;

    public static int Main()
    {
        var exitCode = 0;
        try
        {
            TestGroupNodeIsNeverInvalid();
            TestEmptyPathDoesNotThrow();
            TestLocalPathsWithSpacesAndUnicode();
            TestMissingLocalPathBecomesInvalidAfterStatusUpdate();
            TestUnreachableUncDoesNotBlockInvalidGetter();
            TestUnreachableUncDoesNotBlockStatusUpdateStart();
            Console.WriteLine("All RepositoryNode invalid-path tests passed.");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            exitCode = 1;
        }

        // Unreachable UNC checks can keep thread-pool work alive after a failed assertion.
        Environment.Exit(exitCode);
        return exitCode;
    }

    private static void TestGroupNodeIsNeverInvalid()
    {
        var group = new RepositoryNode
        {
            Id = "group",
            Name = "group",
            IsRepository = false,
        };

        if (group.IsInvalid)
            Fail("A folder group must not be marked invalid.");
    }

    private static void TestEmptyPathDoesNotThrow()
    {
        var node = CreateRepositoryNode(string.Empty);
        var elapsed = TimeUntilReturned(() => { var _ = node.IsInvalid; });
        if (elapsed < 0)
            Fail("Reading IsInvalid blocked on an empty repository path.");
    }

    private static void TestLocalPathsWithSpacesAndUnicode()
    {
        var root = Path.Combine(Path.GetTempPath(), "SourceGit invalid path tests", "仓库 repo");
        Directory.CreateDirectory(root);

        try
        {
            var node = CreateRepositoryNode(root.Replace('\\', '/'));
            node.UpdateStatusAsync(true, null).GetAwaiter().GetResult();

            if (node.IsInvalid)
                Fail("An existing local repository path with spaces and non-English letters must stay valid.");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void TestMissingLocalPathBecomesInvalidAfterStatusUpdate()
    {
        var missing = Path.Combine(Path.GetTempPath(), "SourceGit-missing-" + Guid.NewGuid().ToString("N"));
        var node = CreateRepositoryNode(missing.Replace('\\', '/'));
        node.UpdateStatusAsync(true, null).GetAwaiter().GetResult();

        if (!node.IsInvalid)
            Fail("A missing local repository path must be marked invalid after the status check.");
    }

    private static void TestUnreachableUncDoesNotBlockInvalidGetter()
    {
        var node = CreateRepositoryNode("//192.0.2.1/share/repo");
        var elapsed = TimeUntilReturned(() => { var _ = node.IsInvalid; });
        if (elapsed < 0)
            Fail("Reading IsInvalid blocked on an unreachable UNC path.");
    }

    private static void TestUnreachableUncDoesNotBlockStatusUpdateStart()
    {
        var node = CreateRepositoryNode("//192.0.2.1/share/repo-status");
        var elapsed = TimeUntilReturned(() => { node.UpdateStatusAsync(true, null); });
        if (elapsed < 0)
            Fail("UpdateStatusAsync blocked the caller while checking an unreachable UNC path.");
    }

    private static RepositoryNode CreateRepositoryNode(string id)
    {
        return new RepositoryNode
        {
            Id = id,
            Name = "repo",
            IsRepository = true,
        };
    }

    private static int TimeUntilReturned(Action action)
    {
        var task = Task.Run(action);
        var sw = Stopwatch.StartNew();
        if (!task.Wait(BlockLimitMs))
            return -1;

        sw.Stop();
        task.GetAwaiter().GetResult();
        return (int)sw.ElapsedMilliseconds;
    }

    private static void Fail(string message)
    {
        throw new InvalidOperationException(message);
    }
}
