using LanPad.Controller.Controls;

namespace LanPad.Controller;

public sealed class InfoPage : ContentPage
{
    public InfoPage()
    {
        Ui.StylePage(this);
        Title = "Información";
        Content = BuildContent();
    }

    private View BuildContent()
    {
        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 6
        };
        header.Add(Ui.BackButton(this), 0, 0);
        header.Add(new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Spacing = 2,
            Children =
            {
                Ui.Text("Información", 24, bold: true)
            }
        }, 1, 0);

        return new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(18, 18, 18, 36),
                Spacing = 14,
                Children =
                {
                    header,
                    Ui.Card(
                        Ui.Section("Conexión"),
                        Ui.Text("LanPad busca la PC por la red local. Si el router bloquea el descubrimiento, escribe la IP y el puerto 47820 a mano o escanea el QR que muestra la PC.", 13),
                        Ui.Text("El firewall de Windows debe dejar pasar TCP 47820 y UDP 47821. Con el perfil de red en Público, el celular no podrá entrar.", 13),
                        Ui.Text("Una VPN o dos adaptadores pueden cambiar la ruta. Si no conecta, usa la IP del adaptador que está en la misma red que el celular.", 13, muted: true)),
                    Ui.Card(
                        Ui.Section("Teclado y control"),
                        Ui.Text("El touchpad mueve el cursor. El botón Toque mueve el cursor al punto que toques.", 13),
                        Ui.Text("La barra lateral derecha desplaza la PC. Desliza hacia arriba o hacia abajo sin usar dos dedos.", 13),
                        Ui.Text("El teclado envía el texto mientras escribes. Las teclas especiales llegan como pulsaciones reales y Ctrl, Alt, Win y Shift quedan armados para la siguiente tecla.", 13),
                        Ui.Text("Dentro del campo de texto, evita mover el cursor desde el celular: la PC recibe esos cambios como texto.", 13, muted: true)),
                    Ui.Card(
                        Ui.Section("Energía"),
                        Ui.Text("Suspender, apagar o reiniciar pueden fallar si Windows no le da permiso a LanPad. La app nunca pide elevación.", 13),
                        Ui.Text("El botón Encender PC usa Wake-on-LAN. La placa y el driver de la tarjeta tienen que tenerlo activado.", 13)),
                    Ui.Card(
                        Ui.Section("Privacidad"),
                        Ui.Text("Todo pasa por tu red local. Sin cuentas, sin nube y sin telemetría.", 13),
                        Ui.Text("El portapapeles se queda en la PC. Los secretos de emparejamiento se guardan cifrados en el celular.", 13)),
                    Ui.Card(
                        Ui.Section("Ajustes"),
                        Ui.Text("La sensibilidad y la aceleración cambian cómo responde el cursor.", 13),
                        Ui.Text("Toque para posicionar hace clic donde tocas en vez de arrastrar. La vibración acompaña los clics y los cambios de modo.", 13))
                }
            }
        };
    }
}
