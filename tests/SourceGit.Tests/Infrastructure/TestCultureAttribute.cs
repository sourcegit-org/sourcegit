using System.Globalization;
using System.Reflection;

using Xunit.v3;

namespace SourceGit.Tests
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class TestCultureAttribute(string cultureName) : BeforeAfterTestAttribute
    {
        private CultureInfo? _previousCulture;

        public override void Before(MethodInfo methodUnderTest, IXunitTest test)
        {
            _previousCulture = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        }

        public override void After(MethodInfo methodUnderTest, IXunitTest test)
        {
            if (_previousCulture != null)
                CultureInfo.CurrentCulture = _previousCulture;
        }
    }
}
