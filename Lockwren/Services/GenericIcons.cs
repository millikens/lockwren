using System.Globalization;
using System.Text;
using System.Text.Json;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>
/// Plain icons for things that aren't brands: a garage door, a bank, a cat.
/// They come with Lockwren (Data/icons.json, made by Tools/Lockwren.Icons from
/// Tabler Icons, MIT license), and are all drawn in one neutral color.
///
/// An entry can be given any of them. One without a better icon gets one by
/// itself: by its website, for some businesses that don't let others use their
/// logos, or else by a word in its title. Notes and other fields are never
/// looked at, and nothing is stored in the database.
/// </summary>
internal static class GenericIcons
{
	/// <summary>When a title gets the icon for having one of its words.</summary>
	internal enum By
	{
		Word,
		/// <summary>Vague words, such as Home in "Home Wi-Fi". Two or more
		/// together aren't vague.</summary>
		NothingBetter,
		/// <summary>Never by itself. "Google account" and "Netflix password"
		/// would look the same, and their letters say more.</summary>
		Hand
	}

	/// <summary>Text is the icon's name, then more words for it, and is
	/// translated as a whole: another language can have more words, or fewer.</summary>
	internal sealed record Generic(string Id, string Text, By By = By.Word)
	{
		public string Name => Own.FirstOrDefault() ?? Id;
		/// <summary>In the user's language.</summary>
		public string[] Own => Split(T(Text));
		public string[] English => Split(Text);
		private static string[] Split(string str) => str.Split([',', '、', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}

	// Lockwren.Strings reads these texts: one icon a line. Leave out words that
	// often mean something else in a title, such as Bill or Target.
	internal static readonly Generic[] All =
	{
		new("home", "Home, house, apartment", By.NothingBetter),
		new("car-garage", "Garage, garage door, carport"),
		new("door", "Door, front door, entrance"),
		new("car-door", "Car door, car window"),
		new("window", "Window"),
		new("fence", "Gate, fence", By.NothingBetter),
		new("key", "Key, keys", By.Hand),
		new("lock", "Lock, padlock, door lock", By.Hand),
		new("vault", "Safe, vault, safe deposit box"),
		new("alarm-smoke", "Smoke detector, smoke alarm, fire alarm"),
		new("shield-lock", "Alarm system, burglar alarm, home security"),
		new("device-cctv", "Security camera, CCTV, webcam"),
		new("bell-ringing", "Doorbell, intercom"),
		new("temperature", "Thermostat, heating, heat pump"),
		new("air-conditioning", "Air conditioner, air conditioning"),
		new("bulb", "Light, lights, lamp"),
		new("smart-home", "Smart home, home automation"),
		new("solar-panel", "Solar panels, solar"),
		new("charging-pile", "EV charger, charging station, wallbox"),
		new("wash-machine", "Washing machine, laundry, dryer"),
		new("fridge", "Refrigerator, fridge, freezer"),
		new("cooker", "Oven, stove, cooker"),
		new("vacuum-cleaner", "Vacuum cleaner, robot vacuum"),
		new("elevator", "Elevator"),
		new("lawn-mower", "Lawn mower, lawn"),
		new("plant", "Garden, gardening, plants"),
		new("pool", "Swimming pool, pool, hot tub"),
		new("grill", "Grill, barbecue, BBQ"),
		new("armchair", "Furniture, couch, sofa"),
		new("bed", "Bed, bedroom, mattress"),
		new("building-estate", "Real estate, mortgage, rent, landlord"),
		new("building-community", "Homeowners association, HOA, condo, neighborhood"),
		new("bolt", "Electricity, electric, power company"),
		new("droplet", "Water, water bill, plumber"),
		new("flame", "Gas, natural gas, gas company"),
		new("trash", "Trash, garbage, recycling, waste collection"),
		new("router", "Router, modem"),
		new("wifi", "Wi-Fi, wifi, wireless, hotspot"),
		new("world", "Website, internet, web", By.Hand),
		new("phone", "Phone, telephone, landline, voicemail", By.NothingBetter),
		new("device-mobile", "Cell phone, mobile phone, smartphone, SIM card"),
		new("device-tablet", "Tablet"),
		new("device-laptop", "Laptop, notebook"),
		new("device-desktop", "Computer, desktop, PC, workstation"),
		new("printer", "Printer, scanner"),
		new("server", "Server, hosting, web hosting"),
		new("database", "Database, SQL"),
		new("cloud", "Cloud, cloud storage", By.NothingBetter),
		new("archive", "Archive, backup"),
		new("device-usb", "USB drive, flash drive, hard drive, NAS"),
		new("terminal-2", "Terminal, SSH, command line"),
		new("code", "Programming, developer, software, API"),
		new("app-window", "App, application", By.Hand),
		new("firewall-flame", "Antivirus, firewall"),
		new("network", "Network, VPN, remote access"),
		new("device-tv", "TV, television, streaming"),
		new("device-speaker", "Speaker, stereo"),
		new("device-watch", "Watch, smartwatch"),
		new("camera", "Camera, photo, photos, photography"),
		new("headphones", "Headphones, audiobooks"),
		new("microphone", "Microphone, podcast, karaoke"),
		new("robot", "Robot, AI, chatbot"),
		new("device-gamepad-2", "Games, game, gaming, console"),
		new("building-bank", "Bank, banking, checking account, savings account"),
		new("credit-card", "Credit card, debit card, bank card"),
		new("pig-money", "Savings, piggy bank"),
		new("wallet", "Wallet, payment, payments"),
		new("currency-bitcoin", "Cryptocurrency, crypto, bitcoin"),
		new("chart-line", "Investments, stocks, brokerage, trading"),
		new("receipt-tax", "Taxes, tax, tax return"),
		new("receipt", "Receipt, invoice, bills, billing"),
		new("umbrella", "Insurance"),
		new("coins", "Pension, retirement, 401k"),
		new("calculator", "Calculator, accounting, bookkeeping"),
		new("cash", "Cash, ATM, loan"),
		new("shopping-cart", "Shopping, online store, shop, marketplace"),
		new("basket", "Groceries, grocery store, supermarket"),
		new("shirt", "Clothes, clothing, fashion"),
		new("shoe", "Shoes"),
		new("diamond", "Jewelry, jeweler"),
		new("gift", "Gift, gifts, gift card"),
		new("tag", "Rewards, coupons, loyalty card, discount"),
		new("package", "Package, parcel, delivery, shipping"),
		new("tools", "Tools, hardware store, repair, DIY"),
		new("tools-kitchen-2", "Restaurant, food, catering"),
		new("pizza", "Pizza, takeout"),
		new("coffee", "Coffee, café, tea"),
		new("beer", "Beer, bar, pub, brewery"),
		new("bottle", "Wine, liquor"),
		new("chef-hat", "Recipes, cooking"),
		new("car", "Car, vehicle, auto"),
		new("motorbike", "Motorcycle, motorbike, scooter"),
		new("bike", "Bicycle, bike, cycling"),
		new("bus", "Bus, public transportation, transit"),
		new("train", "Train, railroad, subway"),
		new("plane", "Airplane, airline, flight, airport, travel"),
		new("sailboat", "Sailboat, boat, sailing, marina"),
		new("ship", "Ship, cruise, ferry"),
		new("steering-wheel", "Rental car, car sharing, taxi, driving school"),
		new("gas-station", "Gas station, fuel"),
		new("parking", "Parking, parking garage, parking permit"),
		new("road", "Road, toll, toll road"),
		new("caravan", "Camper, RV, motorhome"),
		new("tent", "Tent, camping, campground"),
		new("truck", "Truck, moving company"),
		new("luggage", "Luggage, hotel, vacation"),
		new("map", "Map, maps, navigation, GPS", By.NothingBetter),
		new("e-passport", "Passport, travel document"),
		new("beach", "Beach, vacation home"),
		new("stethoscope", "Doctor, clinic, medical"),
		new("building-hospital", "Hospital"),
		new("dental", "Dentist, dental, orthodontist"),
		new("pill", "Pharmacy, medicine, prescription"),
		new("heartbeat", "Health, health insurance, patient portal"),
		new("eyeglass", "Glasses, optician, eye doctor"),
		new("barbell", "Gym, fitness, workout"),
		new("run", "Running, sports"),
		new("yoga", "Yoga, meditation"),
		new("scissors", "Hairdresser, barber, salon, haircut"),
		new("baby-carriage", "Baby, child care, daycare, kindergarten"),
		new("paw", "Pet, pets, vet, veterinarian"),
		new("dog", "Dog"),
		new("cat", "Cat"),
		new("horse", "Horse, riding"),
		new("users", "Family, parents, kids, children", By.NothingBetter),
		new("user", "Account, login, user", By.Hand),
		new("briefcase", "Work, job, office, business", By.NothingBetter),
		new("id-badge-2", "Employee, human resources, payroll"),
		new("file-cv", "Job search, resume, recruiting"),
		new("school", "School, university, college, education"),
		new("book", "Book, books, library, e-book"),
		new("certificate", "Certificate, course, training"),
		new("language", "Language, languages, translation"),
		new("note", "Notes, note, journal, diary", By.NothingBetter),
		new("calendar", "Calendar, appointment, event", By.NothingBetter),
		new("mail", "Email, mail, webmail"),
		new("mailbox", "Mailbox, post office, postal service"),
		new("message-circle", "Chat, messages, messenger, forum"),
		new("video", "Video call, video conference, meeting", By.NothingBetter),
		new("social", "Social network, social media"),
		new("building-monument", "Government, city hall, authority"),
		new("id", "ID card, driver's license, drivers license, identity card"),
		new("gavel", "Lawyer, attorney, court, legal"),
		new("signature", "Signature, contract, e-signature"),
		new("license", "License, license key, software license, serial number"),
		new("file-text", "Document, documents, files, PDF", By.NothingBetter),
		new("building-church", "Church, parish"),
		new("heart-handshake", "Charity, donation, volunteering"),
		new("heart", "Dating, love, wedding", By.NothingBetter),
		new("music", "Music, radio, concert"),
		new("movie", "Movies, movie, cinema, film"),
		new("ticket", "Tickets, ticket, theater, museum"),
		new("news", "News, newspaper, magazine"),
		new("ball-football", "Soccer, football, sports club"),
		new("snowflake", "Skiing, ski, winter sports"),
		new("fish", "Fishing, fish, aquarium"),
		new("dice", "Board games, lottery, casino, betting"),
		new("palette", "Art, drawing, design"),
		new("needle-thread", "Sewing, knitting, crafts"),
		new("drone", "Drone"),
		new("sun", "Weather, weather station"),
		new("tractor", "Farm, tractor"),
		new("building-factory", "Factory"),
		new("building-warehouse", "Storage unit, warehouse, shed"),
		new("alert-triangle", "Emergency"),
		new("clock", "Clock, time tracking, timesheet", By.NothingBetter),
		new("password", "Password, passcode, PIN, access code", By.Hand),
		new("auth-2fa", "Two-factor authentication, 2FA, recovery codes", By.NothingBetter),
		new("building-mosque", "Mosque"),
		new("menorah", "Synagogue"),
	};

	/// <summary>Businesses that aren't on the list of brands, by their
	/// websites: what they do, never anything that looks like their logo.</summary>
	internal static readonly (string Id, string Sites)[] Businesses =
	{
		("shopping-cart", "amazon.com amazon.ca amazon.com.mx amazon.com.br amazon.co.uk amazon.de amazon.fr amazon.it amazon.es amazon.nl amazon.se amazon.pl amazon.com.be amazon.ie amazon.com.tr amazon.ae amazon.sa amazon.eg amazon.in amazon.co.jp amazon.com.au amazon.sg"),
		("shopping-cart", "walmart.com costco.com rakuten.com rakuten.co.jp kohls.com shopify.com woocommerce.com"),
		("basket", "kroger.com"),
		("tag", "craigslist.org"),
		("cloud", "aws.amazon.com azure.com portal.azure.com onedrive.com onedrive.live.com cloudflare.com"),
		("mail", "outlook.com outlook.live.com outlook.office.com outlook.office365.com hotmail.com mail.com"),
		("file-text", "office.com microsoft365.com"),
		("app-window", "microsoft.com live.com microsoftonline.com"),
		("message-circle", "slack.com teams.microsoft.com wechat.com skype.com"),
		("device-gamepad-2", "xbox.com minecraft.net nintendo.com gamemaker.io"),
		("briefcase", "linkedin.com salesforce.com malt.com peerlist.io"),
		("social", "meta.com"),
		("heart-handshake", "patreon.com"),
		("palette", "adobe.com pixiv.net"),
		("database", "oracle.com netapp.com"),
		("robot", "openai.com chatgpt.com"),
		("world", "yahoo.com aol.com bing.com firefox.com mozilla.org squarespace.com elementor.com"),
		("code", "gitlab.com npmjs.com unity.com developer.mozilla.org arm.com"),
		("server", "synology.com plesk.com"),
		("network", "wireguard.com"),
		("device-tv", "disneyplus.com primevideo.com hulu.com peacocktv.com plex.tv roku.com panasonic.com"),
		("building-bank", "capitalone.com hsbc.com hsbc.co.uk citi.com citibank.com usbank.com pnc.com ally.com truist.com"),
		("building-bank", "lloydsbank.co.uk natwest.com santander.co.uk halifax.co.uk nationwide.co.uk"),
		("building-bank", "sparkasse.de volksbank.de ing.de dkb.de comdirect.de postbank.de"),
		("credit-card", "mastercard.com"),
		("chart-line", "fidelity.com schwab.com vanguard.com etrade.com"),
		("umbrella", "geico.com statefarm.com progressive.com allstate.com"),
		("receipt-tax", "irs.gov turbotax.com turbotax.intuit.com"),
		("building-monument", "ssa.gov"),
		("id", "login.gov"),
		("id-badge-2", "adp.com"),
		("signature", "docusign.com docusign.net"),
		("heartbeat", "mychart.com mychart.org"),
		("pill", "walgreens.com cvs.com"),
		("device-mobile", "t-mobile.com"),
		("router", "xfinity.com comcast.net spectrum.net"),
		("tools", "homedepot.com lowes.com ifixit.com fluke.com"),
		("device-laptop", "bestbuy.com"),
		("armchair", "wayfair.com"),
		("diamond", "sephora.com"),
		("tent", "rei.com"),
		("pizza", "dominos.com pizzahut.com"),
		("tools-kitchen-2", "chipotle.com"),
		("coffee", "starbucks.com"),
		("luggage", "hyatt.com"),
		("car", "toyota.com"),
		("train", "nationalrail.co.uk"),
		("home", "trulia.com redfin.com"),
		("users", "ancestry.com"),
		("map", "geocaching.com"),
		("camera", "nikon.com nikonusa.com fujifilm.com leica-camera.com")
	};

	private static readonly Dictionary<string, Generic> g_byId = All.ToDictionary(g => g.Id, StringComparer.Ordinal);
	private static readonly Dictionary<string, Generic> g_bySite =
		Businesses.SelectMany(b => b.Sites.Split(' '), (b, str) => (Site: str, b.Id)).ToDictionary(x => x.Site, x => g_byId[x.Id], StringComparer.Ordinal);

	/// <summary>Whether entries get these icons by themselves. Off, they can
	/// still be chosen.</summary>
	public static bool Show { get; set; } = true;

	/// <summary>The icon for an entry without one of its own or a logo, or
	/// null for the letter. For the user interface's thread only.</summary>
	public static EntryIcon? For(string strTitle, string strUrl) =>
		Show && (BySite(strUrl) ?? ByTitle(strTitle)) is Generic g ? Icon(g) : null;

	internal static Generic? BySite(string strUrl) =>
		BrowserUrl.OwnNames(strUrl).Select(str => g_bySite.GetValueOrDefault(str)).FirstOrDefault(g => g != null);

	/// <summary>Only whole words count: Oscar has no car. The most words
	/// together win, then the longest, so "Car insurance" is insurance.</summary>
	internal static Generic? ByTitle(string strTitle)
	{
		if(g_words?.Code != Code) g_words = new WordList(Code);
		string str = Normalize(strTitle.Length > 200 ? strTitle[..200] : strTitle);
		string[] v = str.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		(Generic? Icon, (bool, int, int) Rank) best = default;
		void Consider(Generic g, int nWords, int cch)
		{
			var rank = (g.By == By.Word || nWords > 1, nWords, cch);
			if(best.Icon == null || rank.CompareTo(best.Rank) > 0) best = (g, rank);
		}

		for(int i = 0; i < v.Length; ++i)
			for(int n = 1; n <= g_words.MostWords && i + n <= v.Length; ++n)
			{
				string strWords = string.Join(' ', v, i, n);
				if(g_words.Whole.TryGetValue(strWords, out Generic? g)) Consider(g, n, strWords.Length);
			}
		foreach((string strPart, Generic g) in g_words.Parts)
			if(HasPart(str, strPart)) Consider(g, 1, strPart.Length);
		return best.Icon;
	}

	/// <summary>The words for one language, ready to look up.</summary>
	private sealed class WordList
	{
		public readonly string Code;
		public readonly Dictionary<string, Generic> Whole = new(StringComparer.Ordinal);
		/// <summary>Japanese and Chinese don't put spaces between words, so
		/// these count anywhere. Single characters don't: 本 is a book, but
		/// also in 日本.</summary>
		public readonly List<(string, Generic)> Parts = new();
		public readonly int MostWords = 1;

		public WordList(string strCode)
		{
			Code = strCode;
			foreach(bool bEnglish in new[] { false, true }) // The user's own language goes first
				foreach(Generic g in All)
				{
					if(g.By == By.Hand) continue;
					foreach(string strWord in bEnglish ? g.English : g.Own)
					{
						string str = Normalize(strWord);
						if(str.Length == 0 || !Whole.TryAdd(str, g)) continue;
						MostWords = Math.Max(MostWords, str.Count(ch => ch == ' ') + 1);
						if(str.Length > 1 && str.Any(IsUnspaced)) Parts.Add((str, g));
					}
				}
		}
	}
	private static WordList? g_words;

	private static bool IsUnspaced(char ch) => ch is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF';
	private static bool IsKatakana(char ch) => ch is >= '\u30A1' and <= '\u30FF';

	/// <summary>Whether it's in there, and not inside a longer word in
	/// katakana: ドローン isn't a ローン.</summary>
	private static bool HasPart(string str, string strPart)
	{
		for(int i = 0; (i = str.IndexOf(strPart, i, StringComparison.Ordinal)) >= 0; ++i)
		{
			int iEnd = i + strPart.Length;
			if(!(i > 0 && IsKatakana(str[i]) && IsKatakana(str[i - 1])) &&
				!(iEnd < str.Length && IsKatakana(str[iEnd]) && IsKatakana(str[iEnd - 1]))) return true;
		}
		return false;
	}

	/// <summary>Lower case, without accents, and with one space for whatever is
	/// between words: "Wi-Fi" and "wi fi" are the same.</summary>
	internal static string Normalize(string str)
	{
		try { str = str.Normalize(NormalizationForm.FormKD); }
		catch(ArgumentException) { return string.Empty; } // Half a character: not text
		// Only the accents of European scripts: ガ isn't カ
		str = string.Concat(str.Where(ch => ch is not (>= '\u0300' and <= '\u036F'))).Normalize(NormalizationForm.FormKC);
		var sb = new StringBuilder(str.Length);
		foreach(char ch in str)
		{
			if(char.IsLetterOrDigit(ch) || char.GetUnicodeCategory(ch) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)
				sb.Append(ch == 'ı' ? 'i' : char.ToLowerInvariant(ch)); // Turkish has two kinds of i, and I can be either here
			else if(sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
		}
		return sb.ToString().TrimEnd();
	}

	private sealed record Drawings(string Version, Dictionary<string, string> Icons);
	private static readonly Lazy<Drawings> g_drawings = new(() =>
	{
		using Stream s = typeof(GenericIcons).Assembly.GetManifestResourceStream("icons.json")!;
		return JsonSerializer.Deserialize<Drawings>(s, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!;
	});
	private static readonly Dictionary<string, EntryIcon> g_icons = new(StringComparer.Ordinal);

	/// <summary>The drawings built in, as path data by ID.</summary>
	internal static IReadOnlyDictionary<string, string> Paths => g_drawings.Value.Icons;

	internal static EntryIcon Icon(Generic g)
	{
		if(!g_icons.TryGetValue(g.Id, out EntryIcon? icon)) g_icons[g.Id] = icon = EntryIcon.FromLines(Paths[g.Id]);
		return icon;
	}
}
