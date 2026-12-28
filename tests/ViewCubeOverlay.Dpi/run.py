from subprocess import check_output,run
from pathlib import Path
import re,sys
d=Path(__file__).resolve().parent
repo=d.parents[1]
fixture=d/'obj/fixture'
fixture.mkdir(exist_ok=True,parents=True)
sha=sys.argv[1] if len(sys.argv)>1 else None
if sha and not re.fullmatch('[0-9a-fA-F]{7,40}',sha):
    sys.exit('Expected a local commit SHA')
def source(name):
    path='src/ViewCubeOverlay/'+name
    if sha:
        return check_output(['git','show',sha+':'+path],cwd=repo).decode('utf-8-sig').replace('\r\n','\n')
    return (repo/path).read_text(encoding='utf-8-sig')
s=source('ViewCubeWindow.xaml.cs')
x=source('SettingsWindow.xaml')
print('Source',sha or 'local worktree','| simulated monitor APIs and layout',flush=True)
cs=s[s.index('    private void PositionOverRenga()'):s.index('    [DllImport',s.index('    private void PositionOverRenga()'))]
cs+=s[s.index('    private static void FitSettingsWindow'):s.index('    private void SettingsUi_SettingsChanged')]
for k in ('MinWidth','MinHeight','Width','Height'):
    cs+='    const double Default'+k+' = '+re.search(r'\b'+k+r'="([0-9]+)"',x)[1]+';\n'
for k in ('BaseWindowWidth','BaseWindowHeight','MaxScale'):
    cs+=re.search(r'public const double '+k+r' = [0-9.]+;',source('ViewCubeSettings.cs'))[0]+'\n'
(fixture/'Methods.g.cs').write_text('using static ViewCubeOverlay.OverlayPlacement;\nusing System.Runtime.InteropServices;\npartial class Lab {\n'+cs+'}\n',encoding='utf-8')
(fixture/'Placement.g.cs').write_text(source('OverlayPlacement.cs'),encoding='utf-8')
build=run(['dotnet','build','-c','Release','-p:UseSharedCompilation=false','-p:NuGetAudit=false','-v:q'],cwd=d)
if build.returncode: sys.exit(1)
sys.exit(run(['dotnet','bin/Release/net8.0/Dpi.dll'],cwd=d).returncode)
