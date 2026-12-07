using DBPBusinessCardEditable.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using QRCoder;
using SkiaSharp;
using System.IO;

namespace DBPBusinessCardEditable.Controllers
{
    public class QRController : Controller
    {
        private readonly SqliteCardService _service;
        private readonly Microsoft.AspNetCore.Hosting.IWebHostEnvironment _env;
        private readonly Microsoft.Extensions.Logging.ILogger<QRController> _log;

        public QRController(SqliteCardService service,
                            Microsoft.AspNetCore.Hosting.IWebHostEnvironment env,
                            Microsoft.Extensions.Logging.ILogger<QRController> log)
        {
            _service = service;
            _env     = env;
            _log     = log;
        }

        // GET /QR/Generate/{id} — returns a QR PNG that opens the card (token-based URL).
        // {id} is the card TOKEN (the public card page and the owner's QR page use it).
        // An Employee ID is accepted only from that card's own signed-in owner, so nobody can turn
        // someone else's Employee ID into their private card link.
        [HttpGet("/QR/Generate/{id}")]
        public IActionResult Generate(string id)
        {
            var profile = _service.GetByToken(id);
            if (profile is null)
            {
                var byEmpId = _service.Get(id);
                var sam     = HttpContext.Session.GetString("SAM");
                if (byEmpId is not null && !string.IsNullOrWhiteSpace(sam) &&
                    string.Equals(byEmpId.SamAccountName, sam, System.StringComparison.OrdinalIgnoreCase))
                    profile = byEmpId;
            }
            if (profile is null || string.IsNullOrWhiteSpace(profile.CardToken)) return NotFound();

            // Add ?src=qr so HomeController knows this view came from a QR scan
            var url = $"{Request.Scheme}://{Request.Host}/card/{profile.CardToken}?src=qr";
            return BuildQrImage(url);
        }

        // GET /QR/Contact/{token} — "Save Contact" QR: the contact details are stored INSIDE the QR,
        // so scanning it saves the contact on the phone even without internet or access to this site.
        // Token only (never an Employee ID). Inactive/expired cards get no contact QR.
        [HttpGet("/QR/Contact/{token}")]
        public IActionResult Contact(string token)
        {
            var profile = _service.GetByToken(token);
            if (profile is null || string.IsNullOrWhiteSpace(profile.CardToken) || !profile.IsEffectivelyActive)
                return NotFound();

            var cardUrl = $"{Request.Scheme}://{Request.Host}/card/{profile.CardToken}";
            var vcard   = DBPBusinessCardEditable.Services.VCard.Build(profile, cardUrl);

            // Highest error correction (H, ~30%) so the 80th anniversary logo in the middle can cover
            // part of the code and phones still read it.
            // UTF-8 with the ECI marker, so phones read letters like ñ correctly ("Peña", not "PeÃ±a")
            var data = new QRCodeGenerator().CreateQrCode(vcard, QRCodeGenerator.ECCLevel.H, forceUtf8: true,
                                                          utf8BOM: false, eciMode: QRCodeGenerator.EciMode.Utf8);

            // Always build from the latest card details
            Response.Headers["Cache-Control"] = "no-store";
            return File(RenderWithLogo(data, 16, ContactLogoFile, ContactLogoFraction, ContactLogoPad, ContactLogoCorner), "image/png");
        }

        // Logo in the middle of each QR (files in wwwroot)
        private const string CardLogoFile        = "dbp-logo.png";       // Open Card QR
        private const float  CardLogoFraction    = 0.26f;
        private const float  CardLogoPad         = 0.02f;                // white border around the logo
        private const string ContactLogoFile     = "dbp-80th-logo.png";  // Save Contact QR (80th anniversary)
        // Logo height as a share of the QR width (no white border).
        // Tested with a QR reader on a card with every field filled: 0.20 reads as well as the same QR
        // with no logo; 0.21 and up start to need extra effort. Do not go above 0.20.
        private const float  ContactLogoFraction = 0.20f;
        private const float  ContactLogoPad      = 0f;                   // no white border
        private const float  ContactLogoCorner   = 0.075f;               // matches the logo's own rounded corners

        private IActionResult BuildQrImage(string url)
        {
            var data = new QRCodeGenerator().CreateQrCode(url, QRCodeGenerator.ECCLevel.H);
            return File(RenderWithLogo(data, 20, CardLogoFile, CardLogoFraction, CardLogoPad, 0f), "image/png");
        }

        /// <summary>
        /// Draws the QR code with a logo in the middle, on a white backing (with an optional white border)
        /// so no QR squares show through transparent parts of the logo. The logo keeps its own shape.
        /// The QR must use error correction H so it still scans with the middle covered.
        /// If the logo is missing or drawing fails, a plain QR (no logo) is returned.
        /// </summary>
        /// <param name="logoFraction">Logo's longer side as a share of the QR width.</param>
        /// <param name="padFraction">White border around the logo as a share of the QR width (0 = none).</param>
        /// <param name="cornerFraction">Corner rounding of the backing as a share of the logo width (0 = default).</param>
        private byte[] RenderWithLogo(QRCodeData data, int pixelsPerModule, string logoFile,
                                      float logoFraction, float padFraction, float cornerFraction)
        {
            byte[] qrBytes = new PngByteQRCode(data).GetGraphic(pixelsPerModule);
            try
            {
                using SKBitmap qrBmp = SKBitmap.Decode(qrBytes);
                if (qrBmp == null) return qrBytes;

                int size = qrBmp.Width;
                using SKBitmap output = new SKBitmap(size, size);
                using SKCanvas canvas = new SKCanvas(output);
                // SkiaSharp 3+/4: draw through SKImage (DrawBitmap without sampling options is obsolete).
                // Nearest-neighbour keeps the QR squares sharp at 1:1.
                using (SKImage qrImage = SKImage.FromBitmap(qrBmp))
                    canvas.DrawImage(qrImage, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));

                string logoPath = Path.Combine(_env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"), logoFile);
                if (System.IO.File.Exists(logoPath))
                {
                    using SKBitmap logo = SKBitmap.Decode(logoPath);
                    if (logo != null)
                    {
                        // Keep the logo's own proportions: the longer side gets logoFraction of the QR width
                        float longSide = size * logoFraction;
                        float lw = logo.Width >= logo.Height ? longSide : longSide * logo.Width / logo.Height;
                        float lh = logo.Height >= logo.Width ? longSide : longSide * logo.Height / logo.Width;
                        float lx = (size - lw) / 2f;
                        float ly = (size - lh) / 2f;
                        float pad = size * padFraction;
                        float radius = cornerFraction > 0 ? lw * cornerFraction : 10f;

                        // White backing (logo shape + optional border) so no QR squares show through
                        using var whitePaint = new SKPaint { IsAntialias = true, Color = SKColors.White };
                        canvas.DrawRoundRect(new SKRoundRect(
                            new SKRect(lx - pad, ly - pad, lx + lw + pad, ly + lh + pad), radius, radius),
                            whitePaint);

                        // SkiaSharp 3+/4 replaced FilterQuality with SKSamplingOptions
                        using var logoPaint = new SKPaint { IsAntialias = true };
                        using SKImage logoImage = SKImage.FromBitmap(logo);
                        canvas.DrawImage(logoImage,
                            new SKRect(lx, ly, lx + lw, ly + lh),
                            new SKSamplingOptions(SKCubicResampler.Mitchell),
                            logoPaint);
                    }
                }
                else
                {
                    _log.LogWarning("QR logo file not found: {Path}. Returning a plain QR code.", logoPath);
                }

                using SKImage img = SKImage.FromBitmap(output);
                using SKData finalData = img.Encode(SKEncodedImageFormat.Png, 100);
                return finalData.ToArray();
            }
            catch (System.Exception ex)
            {
                // Still return a working QR (without the logo), but leave a note in the log
                _log.LogWarning(ex, "QR logo rendering failed; returning a plain QR code.");
                return qrBytes;
            }
        }
    }
}
