using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Standard Unity Web template: keep browser scrolling/autoscroll out of the game.
// No change to native builds, the scene, or user controls outside the canvas.
public sealed class OrigamiWebInputPostprocessor : IPostprocessBuildWithReport
{
    public int callbackOrder => 100;
    public void OnPostprocessBuild(BuildReport report)
    {
        if(report.summary.platform!=BuildTarget.WebGL)return;
        var path=Path.Combine(report.summary.outputPath,"index.html");
        if(!File.Exists(path)){Debug.LogWarning("Origami: Web index.html not found; input guard not installed.");return;}
        string html=File.ReadAllText(path);
        if(html.Contains("origami-web-input-guard"))return;
        const string script=@"
<script id='origami-web-input-guard'>
(function(){
  var canvas=document.getElementById('unity-canvas') || document.querySelector('canvas');
  if(!canvas)return;
  if(!canvas.hasAttribute('tabindex'))canvas.tabIndex=-1;
  canvas.addEventListener('pointerdown',function(e){
    canvas.focus({preventScroll:true});
  },{passive:false});
  canvas.addEventListener('mousedown',function(e){if(e.button===1)e.preventDefault();},{passive:false});
  canvas.addEventListener('auxclick',function(e){if(e.button===1)e.preventDefault();},{passive:false});
  canvas.addEventListener('contextmenu',function(e){e.preventDefault();});
  canvas.addEventListener('wheel',function(e){e.preventDefault();},{passive:false});
  function key(e){
    if(document.activeElement!==canvas)return;
    if(e.key==='Alt'||(e.ctrlKey&&!e.altKey&&e.key.toLowerCase()==='z'))e.preventDefault();
  }
  window.addEventListener('keydown',key,true);
  window.addEventListener('keyup',key,true);
})();
</script>
";
        int pos=html.LastIndexOf("</body>",System.StringComparison.OrdinalIgnoreCase);
        if(pos<0){Debug.LogWarning("Origami: Web template has no body closing tag; input guard not installed.");return;}
        File.WriteAllText(path,html.Insert(pos,script));
        Debug.Log("Origami: Web mouse input guard installed.");
    }
}
