// ============================================================================
//  OPCIONAL: seleccionar elementos con un clic en la superficie de diseño.
//
//  Está DESACTIVADO por defecto (todo el archivo queda dentro de #if), así que no afecta la compilación.
//
//  Para activarlo:
//   1) Instala por NuGet el paquete  Microsoft.WinForms.Designer.SDK  en el proyecto.
//   2) Agrega la constante DESIGNER_SDK en el .csproj:
//
//        <PropertyGroup>
//          <DefineConstants>$(DefineConstants);DESIGNER_SDK</DefineConstants>
//        </PropertyGroup>
//
//   3) Cambia el namespace de abajo para que coincida con el de AccordionControl.cs.
//   4) Recompila y reabre el diseñador.
//
//  NO está verificado contra el SDK: los nombres de miembros se tomaron de que el SDK es una
//  refactorización del ControlDesigner clásico. Si el compilador marca un error en este archivo,
//  simplemente quita DESIGNER_SDK y el control sigue funcionando igual (con selección desde la
//  bandeja de componentes o el combo de Propiedades).
// ============================================================================
#if DESIGNER_SDK
using Microsoft.DotNet.DesignTools.Designers;

namespace JMTControls.NetCore.Controls;

/// <summary>
/// Hace que, en el diseñador, un clic sobre un grupo / ítem / botón del footer llegue al control
/// (que entonces selecciona ese elemento y lo muestra en la ventana Propiedades).
/// Un clic en la hamburguesa, el buscador o el espacio vacío sigue seleccionando el control completo.
/// </summary>
public class AccordionControlDesigner : ControlDesigner
{
    // El punto llega en coordenadas de pantalla
    protected override bool GetHitTest(System.Drawing.Point point)
    {
        return Control is AccordionControl acc && acc.DesignHitTest(acc.PointToClient(point));
    }

#if DESIGNER_SDK_ASSOCIATED
    // OPCIONAL (agrega la constante DESIGNER_SDK_ASSOCIATED para probarlo): le dice al diseñador cuáles son los
    // componentes "asociados" a este control, de modo que el comando Eliminar los elimine junto con él.
    // Si el compilador marca error en esta línea, quita la constante: la limpieza ya también se hace desde el control.
    public override System.Collections.ICollection AssociatedComponents =>
        Control is AccordionControl acc ? acc.DesignAllElements() : base.AssociatedComponents;
#endif
}
#endif