## Summary

Describe the changes made in this pull request and why they are needed.

## Verification Checklist

- [ ] `dotnet test BorderlessGaming.Tests/BorderlessGaming.Tests.csproj -c Release -m:1` passes cleanly (`0` failures)
- [ ] `dotnet build BorderlessGaming/BorderlessGaming.csproj -c Release -r win-x64` succeeds
- [ ] If UI strings changed, all built-in `.json` files in `Languages/` keep matching keys (`LocalizationParityTests` passes) and contain **no comments**
- [ ] Modified or newly created non-JSON source files comply with GPLv2 Section 2(a) attribution headers
