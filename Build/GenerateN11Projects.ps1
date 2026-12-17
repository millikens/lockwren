# Generates SDK-style *_N11.csproj files from the existing *_N48.csproj files,
# copying the exact Compile / EmbeddedResource / ProjectReference item lists.
param([string]$Root = 'C:\Code\KeePass_N11')

$ns = 'http://schemas.microsoft.com/developer/msbuild/2003'

function Convert-Project([string]$src, [string]$dst, [string]$props, [string]$extra = '') {
	[xml]$x = Get-Content -Raw -Encoding UTF8 $src
	$m = New-Object Xml.XmlNamespaceManager $x.NameTable
	$m.AddNamespace('m', $ns)

	$sb = New-Object Text.StringBuilder
	[void]$sb.AppendLine('<Project Sdk="Microsoft.NET.Sdk">')
	[void]$sb.AppendLine('  <!-- Generated from ' + (Split-Path $src -Leaf) + ' for .NET 11 -->')
	[void]$sb.AppendLine('  <PropertyGroup>')
	[void]$sb.Append($props)
	[void]$sb.AppendLine('  </PropertyGroup>')
	if($extra) { [void]$sb.Append($extra) }

	foreach($kind in 'Compile', 'EmbeddedResource') {
		$nodes = $x.SelectNodes("//m:ItemGroup/m:$kind", $m)
		if($nodes.Count -eq 0) { continue }
		[void]$sb.AppendLine('  <ItemGroup>')
		foreach($n in $nodes) {
			$inc = [Security.SecurityElement]::Escape($n.GetAttribute('Include'))
			$children = @($n.ChildNodes | Where-Object {
				$_.NodeType -eq 'Element' -and $_.LocalName -in 'Link', 'DependentUpon', 'LogicalName' })
			if($children.Count -eq 0) { [void]$sb.AppendLine("    <$kind Include=""$inc"" />"); continue }
			[void]$sb.AppendLine("    <$kind Include=""$inc"">")
			foreach($c in $children) {
				[void]$sb.AppendLine("      <$($c.LocalName)>$([Security.SecurityElement]::Escape($c.InnerText))</$($c.LocalName)>")
			}
			[void]$sb.AppendLine("    </$kind>")
		}
		[void]$sb.AppendLine('  </ItemGroup>')
	}

	$refs = $x.SelectNodes('//m:ItemGroup/m:ProjectReference', $m)
	if($refs.Count -gt 0) {
		[void]$sb.AppendLine('  <ItemGroup>')
		foreach($r in $refs) {
			$inc = $r.GetAttribute('Include') -replace '_N48\.csproj$', '_N11.csproj'
			[void]$sb.AppendLine("    <ProjectReference Include=""$inc"" />")
		}
		[void]$sb.AppendLine('  </ItemGroup>')
	}
	[void]$sb.AppendLine('</Project>')

	[IO.File]::WriteAllText($dst, $sb.ToString().Replace("`n", "`r`n").Replace("`r`r`n", "`r`n"),
		(New-Object Text.UTF8Encoding $true))
	"Wrote $dst"
}

$common = @'
    <TargetFramework>net11.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <EnableDefaultItems>false</EnableDefaultItems>
    <GenerateAssemblyInfo>false</GenerateAssemblyInfo>
    <ImplicitUsings>disable</ImplicitUsings>
    <Nullable>disable</Nullable>
    <LangVersion>latest</LangVersion>
    <SignAssembly>false</SignAssembly>
    <GenerateResourceUsePreserializedResources>true</GenerateResourceUsePreserializedResources>
    <SatelliteResourceLanguages>en</SatelliteResourceLanguages>
    <!-- Legacy-API and platform-analyzer warnings, triaged separately -->
    <NoWarn>$(NoWarn);1591;CA1416;SYSLIB0001;SYSLIB0003;SYSLIB0011;SYSLIB0014;SYSLIB0021;SYSLIB0022;SYSLIB0023;SYSLIB0041;SYSLIB0045;SYSLIB0051;SYSLIB0057;WFO1000;WFDEV001;WFDEV005</NoWarn>

'@

Convert-Project "$Root\KeePassLib\KeePassLib_N48.csproj" "$Root\KeePassLib\KeePassLib_N11.csproj" -extra @'
  <ItemGroup>
    <Compile Include="Security\ProtectedMemory.NetCore.cs" />
    <Compile Include="Cryptography\KeyDerivation\KdfCancellation.cs" />
  </ItemGroup>

'@ -props ($common + @'
    <OutputType>Library</OutputType>
    <RootNamespace>KeePassLib</RootNamespace>
    <AssemblyName>KeePassLib</AssemblyName>

'@)

Convert-Project "$Root\KeePass\KeePass_N48.csproj" "$Root\KeePass\KeePass_N11.csproj" -extra @'
  <ItemGroup>
    <Compile Include="..\KeePassLib\Security\ProtectedMemory.NetCore.cs" Link="KeePassLib\Security\ProtectedMemory.NetCore.cs" />
    <Compile Include="..\KeePassLib\Cryptography\KeyDerivation\KdfCancellation.cs" Link="KeePassLib\Cryptography\KeyDerivation\KdfCancellation.cs" />
  </ItemGroup>

'@ -props ($common + @'
    <OutputType>WinExe</OutputType>
    <RootNamespace>KeePass</RootNamespace>
    <AssemblyName>KeePass</AssemblyName>
    <ApplicationIcon>KeePass.ico</ApplicationIcon>
    <ApplicationManifest>Resources\App.manifest</ApplicationManifest>

'@)

Convert-Project "$Root\Translation\TrlUtil\TrlUtil_N48.csproj" "$Root\Translation\TrlUtil\TrlUtil_N11.csproj" ($common + @'
    <OutputType>WinExe</OutputType>
    <RootNamespace>TrlUtil</RootNamespace>
    <AssemblyName>TrlUtil</AssemblyName>
    <ApplicationIcon>Resources\KeePass.ico</ApplicationIcon>
    <ApplicationManifest>Resources\App.manifest</ApplicationManifest>
    <DefineConstants>$(DefineConstants);KeeTranslationUtility</DefineConstants>

'@)



# Cross-platform KeePassLib (no WinForms / System.Drawing) for the Avalonia app
Convert-Project "$Root\KeePassLib\KeePassLib_N48.csproj" "$Root\KeePassLib\KeePassLib_Core.csproj" -extra @'
  <ItemGroup>
    <Compile Include="Security\ProtectedMemory.NetCore.cs" />
    <Compile Include="Cryptography\KeyDerivation\KdfCancellation.cs" />
    <Compile Include="Utility\CoreServices.cs" />
  </ItemGroup>

'@ -props @'
    <TargetFramework>net11.0</TargetFramework>
    <EnableDefaultItems>false</EnableDefaultItems>
    <GenerateAssemblyInfo>false</GenerateAssemblyInfo>
    <ImplicitUsings>disable</ImplicitUsings>
    <Nullable>disable</Nullable>
    <LangVersion>latest</LangVersion>
    <SignAssembly>false</SignAssembly>
    <OutputType>Library</OutputType>
    <RootNamespace>KeePassLib</RootNamespace>
    <AssemblyName>KeePassLib</AssemblyName>
    <DefineConstants>$(DefineConstants);KeePassLibCore</DefineConstants>
    <NoWarn>$(NoWarn);1591;CA1416;SYSLIB0006;SYSLIB0014;SYSLIB0021;SYSLIB0022;SYSLIB0023;SYSLIB0041;SYSLIB0045;SYSLIB0057</NoWarn>

'@
# WinForms-only helpers are left out of the cross-platform library, and DPAPI
# comes from the ProtectedData package (it is in-box only for net*-windows)
$core = "$Root\KeePassLib\KeePassLib_Core.csproj"
$coreTail = @'
  <ItemGroup>
    <Compile Remove="Utility\GfxUtil.cs" />
    <Compile Remove="Utility\MessageService.cs" />
    <Compile Remove="Utility\MonoWorkarounds.cs" />
    <Compile Remove="Translation\KPControlCustomization.cs" />
    <Compile Remove="Translation\KPFormCustomization.cs" />
    <Compile Remove="Translation\KPStringTable.cs" />
    <Compile Remove="Translation\KPTranslation.cs" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="System.Security.Cryptography.ProtectedData" Version="10.0.0" />
  </ItemGroup>
</Project>
'@
$t = [IO.File]::ReadAllText($core)
$t = $t.Substring(0, $t.LastIndexOf('</Project>')) + $coreTail
[IO.File]::WriteAllText($core, $t, (New-Object Text.UTF8Encoding $false))
"Patched $core"
