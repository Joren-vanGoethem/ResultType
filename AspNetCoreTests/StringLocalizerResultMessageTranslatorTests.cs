using System.Globalization;
using AspNetCoreTests.Localization;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCoreTests.Localization
{
    /// <summary>The marker type for <c>Localization/TranslatorMessages.en.resx</c> and <c>.nl.resx</c>. No neutral file.</summary>
    public sealed class TranslatorMessages;
}

namespace AspNetCoreTests
{
    /// <summary>A smart enum: a class whose <see cref="ToString"/> names the value.</summary>
    public sealed class ShippingState
    {
        public static readonly ShippingState Shipped = new("Shipped");

        private ShippingState(string name) => Name = name;

        public string Name { get; }

        public override string ToString() => Name;
    }

    /// <summary>Keys whose translation keys the test resources do or do not hold.</summary>
    internal static class TranslatorKeys
    {
        public static readonly ValidationKeyDefinition Missing =
            ValidationKeyDefinition.Create("Order.Missing", "order.missing").WithStringParameter("id");

        public static readonly ValidationKeyDefinition Total =
            ValidationKeyDefinition.Create("order.total").WithDecimalParameter("total").WithDecimalParameter("limit");

        /// <summary>The resources hold <c>order.cancelled</c>, not the key <c>Order.Cancelled</c>.</summary>
        public static readonly ValidationKeyDefinition Cancelled = ValidationKeyDefinition.Create("Order.Cancelled", "order.cancelled");

        /// <summary>In the English resources only.</summary>
        public static readonly ValidationKeyDefinition OnlyEnglish = ValidationKeyDefinition.Create("order.onlyEnglish");

        /// <summary>In no resources.</summary>
        public static readonly ValidationKeyDefinition Unknown = ValidationKeyDefinition.Create("order.unknown");

        public static readonly ValidationKeyDefinition State =
            ValidationKeyDefinition.Create("order.state").WithEnumParameter<ShippingState>("state");
    }

    public class StringLocalizerResultMessageTranslatorTests
    {
        private static readonly CultureInfo English = new("en");

        private static StringLocalizerResultMessageTranslator<TranslatorMessages> Create(
            Action<StringLocalizerResultMessageTranslatorOptions>? configure = null)
        {
            var services = new ServiceCollection().AddLogging().AddLocalization();
            services.Configure<StringLocalizerResultMessageTranslatorOptions>(options => configure?.Invoke(options));
            services.AddSingleton<StringLocalizerResultMessageTranslator<TranslatorMessages>>();
            return services.BuildServiceProvider().GetRequiredService<StringLocalizerResultMessageTranslator<TranslatorMessages>>();
        }

        private static T InCulture<T>(string name, Func<T> action)
        {
            var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(name);
            try
            {
                return action();
            }
            finally
            {
                (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
            }
        }

        private static string Translate(string culture, ValidationKeyDefinition key, params object?[] parameters)
            => InCulture(culture, () => Create().Translate(key, parameters));

        [Fact]
        public void Translate_LooksUpTheTranslationKey_NotTheKey()
        {
            Assert.Equal("Bestelling werd geannuleerd.", Translate("nl", TranslatorKeys.Cancelled));
        }

        [Fact]
        public void Translate_FillsThePlaceholders()
        {
            Assert.Equal("Order A-1 does not exist.", Translate("en", TranslatorKeys.Missing, "A-1"));
            Assert.Equal("Bestelling A-1 bestaat niet.", Translate("nl", TranslatorKeys.Missing, "A-1"));
        }

        [Fact]
        public void Translate_UsesTheParentCulture_ForASpecificCulture()
        {
            Assert.Equal("Bestelling A-1 bestaat niet.", Translate("nl-BE", TranslatorKeys.Missing, "A-1"));
        }

        [Fact]
        public void MissingInTheCurrentCulture_FallsBackToTheDefaultCulture()
        {
            var translator = Create(o => o.DefaultCulture = English);

            Assert.Equal("Only in English.", InCulture("nl", () => translator.Translate(TranslatorKeys.OnlyEnglish)));
            Assert.Equal("Order A-1 does not exist.", InCulture("fr-FR", () => translator.Translate(TranslatorKeys.Missing, "A-1")));
        }

        [Fact]
        public void DefaultCultureFallback_RestoresTheUiCulture()
        {
            var translator = Create(o => o.DefaultCulture = English);

            var after = InCulture("nl", () =>
            {
                translator.Translate(TranslatorKeys.OnlyEnglish);
                return CultureInfo.CurrentUICulture.Name;
            });

            Assert.Equal("nl", after);
        }

        [Fact]
        public void MissingInTheCurrentCulture_WithoutADefaultCulture_FallsBackToTheKey()
        {
            var translator = Create();

            var found = InCulture("nl", () => translator.TryTranslate(ValidationMessage.Create(TranslatorKeys.OnlyEnglish), out var text) ? text : null);

            Assert.Null(found);
            Assert.Equal("order.onlyEnglish", Translate("nl", TranslatorKeys.OnlyEnglish));
        }

        [Fact]
        public void TryTranslate_ReturnsFalseAndTheTranslationKey_ForAKeyWithNoResource()
        {
            IResultMessageTranslator translator = Create(o => o.DefaultCulture = English);
            var message = ValidationMessage.Create(ValidationKeyDefinition.Create("Order.Unknown", "order.unknown"));

            var (found, text) = InCulture("nl", () => (translator.TryTranslate(message, out var t), t));

            Assert.False(found);
            Assert.Equal("order.unknown", text);
        }

        [Fact]
        public void TryTranslate_ReturnsTrueAndTheText_ForAKeyWithAResource()
        {
            IResultMessageTranslator translator = Create();

            var (found, text) = InCulture("nl", () => (translator.TryTranslate(ValidationMessage.Create(TranslatorKeys.Cancelled), out var t), t));

            Assert.True(found);
            Assert.Equal("Bestelling werd geannuleerd.", text);
        }

        [Fact]
        public void Parameters_AreInvariant_ByDefault()
        {
            Assert.Equal("Totaal 1.5 overschrijdt 1234.5.", Translate("nl-BE", TranslatorKeys.Total, 1.5m, 1234.5m));
        }

        [Fact]
        public void Parameters_FollowTheCurrentCulture_WhenOptedIn()
        {
            var translator = Create(o => o.FormatParametersInCurrentCulture = true);

            Assert.Equal("Totaal 1,5 overschrijdt 1234,5.", InCulture("nl-BE", () => translator.Translate(TranslatorKeys.Total, 1.5m, 1234.5m)));
            Assert.Equal("Total 1.5 exceeds 1234.5.", InCulture("en-US", () => translator.Translate(TranslatorKeys.Total, 1.5m, 1234.5m)));
        }

        [Fact]
        public void Parameters_InCurrentCulture_ReadALenientMessagesRawValues()
        {
            var translator = Create(o => o.FormatParametersInCurrentCulture = true);
            var message = ValidationMessage.CreateLenient(TranslatorKeys.Total, 1.5m, 2m, "surplus");

            Assert.Equal("Totaal 1,5 overschrijdt 2.", InCulture("nl-BE", () => translator.Translate(message)));
        }

        [Fact]
        public void PostFormat_RunsOnAFoundTranslation_NotOnTheKeyFallback()
        {
            var translator = Create(o => o.PostFormat = (message, text) => $"{text} [{message.KeyDefinition.Key}]");

            Assert.Equal("Bestelling werd geannuleerd. [Order.Cancelled]", InCulture("nl", () => translator.Translate(TranslatorKeys.Cancelled)));
            Assert.Equal("order.unknown", InCulture("nl", () => translator.Translate(TranslatorKeys.Unknown)));
        }

        [Fact]
        public void ASensitiveParameter_ReachesTheTranslatorWithItsRealValue()
        {
            var key = TranslatorKeys.Total.WithSensitiveParameter("total");

            Assert.Equal("Totaal 1.5 overschrijdt 2.", Translate("nl", key, 1.5m, 2m));
            Assert.Equal(["***", "2"], ValidationMessage.Create(key, 1.5m, 2m).RedactedParameters);
        }

        [Fact]
        public void ASmartEnumParameter_IsFormattedWithItsToString()
        {
            Assert.Equal("Bestelling is Shipped.", Translate("nl", TranslatorKeys.State, ShippingState.Shipped));
        }
    }
}
