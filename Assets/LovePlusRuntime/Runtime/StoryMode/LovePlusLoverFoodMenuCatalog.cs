using System.Collections.Generic;

namespace LovePlus.Scenario
{
    public static partial class LovePlusLoverFoodMenuCatalog
    {
        // 25dfcc/25dd50 preserve the source menu order and apply the original
        // four season masks. 71dd34/71dd18 fall back to category1 for invalid IDs.
        public static IReadOnlyList<int> Foods(uint category, int month)
        {
            var season = LovePlusLoverShopCatalog.Season(month);
            return System.Array.AsReadOnly(Menus[season][category < 29 ? (int)category : 1]);
        }
        public static int Count(uint category, int month) => Foods(category, month).Count;
        internal static IEnumerable<int> SeasonalDishes(int month)
        {
            var tables = Menus[LovePlusLoverShopCatalog.Season(month)];
            var seen = new HashSet<int>();
            for (int category = 1; category < tables.Length; category++)
                foreach (int id in tables[category])
                    if (seen.Add(id)) yield return id;
        }
        public static int Food(uint category, int index, int month)
        {
            var foods = Foods(category, month);
            return index < 0 || index >= foods.Count ? 1 : foods[index];
        }
    }
}
