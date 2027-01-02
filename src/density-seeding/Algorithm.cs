using Landis.Core;
using Landis.Utilities;
using Landis.SpatialModeling;

using System.Collections.Generic;



namespace Landis.Library.Succession.DensitySeeding
{    
    public class Algorithm
    {
        private DensitySeeding.DensitySeedMap seedingData;
        private volatile int timeAtLastCall = -99999;
        private readonly object simulationLock = new object();

        public Algorithm(int successionTimestep)
        {
            // (in-library DensitySeedMap: no separate Seed Dispersal library to initialize)

            seedingData = new DensitySeeding.DensitySeedMap(successionTimestep);

            for (int s = 0; s < Model.Core.Species.Count; s++)
            {
                ISpecies species = Model.Core.Species[s];
                int numCellSide = seedingData.initialize(species.MaxSeedDist, species.EffectiveSeedDist, species.Index);
                seedingData.calculateSquareProbability(species.Index, numCellSide);

                //  Share of each tree's seeds that the kernel window keeps: about 1 means
                //  dispersal neither creates nor loses seeds; less than 1 means seeds that
                //  would land beyond MaxSeedDist are dropped.
                double kernelSum = 0;
                foreach (double[] row in seedingData.prob4square[species.Index])
                    for (int k = 0; k < numCellSide; k++)
                        kernelSum += row[k];
                Model.Core.UI.WriteLine("   Density seeding kernel {0}: {1}x{1} cells, sum = {2:0.0000}, own cell = {3:0.0000}",
                                        species.Name, numCellSide, kernelSum, seedingData.prob4square[species.Index][numCellSide / 2][numCellSide / 2]);
            }
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Runs seed dispersal and establishment for the current timestep, once.
        /// Call this before reproduction starts (it is called from
        /// ExtensionBase.ReproduceCohorts before the parallel site loop), so the
        /// landscape is read while no site is being changed. It is also called
        /// from DoesSpeciesSeedSite as a fallback; the lock makes sure only one
        /// thread runs the simulation and the others wait for its results.
        /// </summary>
        public void PrepareTimestep()
        {
            if (Model.Core.CurrentTime == timeAtLastCall)
                return;

            lock (simulationLock)
            {
                if (Model.Core.CurrentTime == timeAtLastCall)
                    return;

                SimulateOneTimestep();
                //FIXME JSF
                //WriteOutputMaps();
                timeAtLastCall = Model.Core.CurrentTime;
            }
        }

        //---------------------------------------------------------------------

        /// <summary>
        /// Seeding algorithm: determines if a species seeds a site.
        /// <param name="species"></param>
        /// <param name="site">Site that may be seeded.</param>
        /// <returns>true if the species seeds the site.</returns>
        public void DoesSpeciesSeedSite(ISpecies species,
                                        ActiveSite site, out bool established, out double seedlingProportion, ThreadSafeRandom randomGen = null)
        {
            PrepareTimestep();

            int x = site.Location.Column - 1;
            int y = site.Location.Row - 1;
            int s = species.Index;
            seedlingProportion = seedingData.seedDispersal[s][x][y];
            established = seedlingProportion >= 1.0;
        }

        //---------------------------------------------------------------------

        protected void SimulateOneTimestep()
        {
            int speciesCount = Model.Core.Species.Count;

            // Seed production. Only sites with mature cohorts disperse seeds.
            foreach (ActiveSite site in Model.Core.Landscape)
            {
                int x = site.Location.Column - 1;
                int y = site.Location.Row - 1;
                foreach (ISpecies species in Model.Core.Species)
                {
                    int seeds = 0;
                    if (Reproduction.MaturePresent(species, site))
                        seeds = System.Math.Max(Reproduction.DensitySeeds(species, site), 0);
                    seedingData.seedProduction[species.Index][x][y] = seeds;
                }
            }

            // Expected seed rain: seed production convolved with each species' kernel.
            seedingData.ComputeSeedRain();

            // Establishment probability, only where seeds arrive. A species whose shade
            // tolerance is below the site's density class (Reproduction.SufficientResources,
            // the same check the Ward, universal and no-dispersal algorithms apply) gets 0.
            foreach (ActiveSite site in Model.Core.Landscape)
            {
                int x = site.Location.Column - 1;
                int y = site.Location.Row - 1;
                foreach (ISpecies species in Model.Core.Species)
                {
                    int s = species.Index;
                    double probability = 0;
                    if (seedingData.seedRain[s][x][y] > 0 && Reproduction.SufficientResources(species, site))
                    {
                        probability = Reproduction.EstablishmentProbability(species, site);
                        probability = System.Math.Min(System.Math.Max(probability, 0.0), 1.0);
                    }
                    seedingData.emergence_probability[s][x][y] = probability;
                }
            }

            // Established seedlings ~ Poisson(seed rain * establishment probability).
            // Seeds come from the model's random number generator so runs are reproducible.
            int[] randomSeeds = new int[speciesCount];
            for (int s = 0; s < speciesCount; s++)
                randomSeeds[s] = (int)(Model.Core.NextDouble() * int.MaxValue);
            seedingData.DrawEstablishment(randomSeeds);

            // Debug output maps
            //WriteSpeciesMaps();
        }

        //---------------------------------------------------------------------

        private void WriteSpeciesMaps()
        {
            foreach (ISpecies species in Model.Core.Species)
            {
                string treepath = MakeSpeciesSeednumberMapName(species.Name);
                int s = species.Index;
                Model.Core.UI.WriteLine("   Writing {0} maps ...", species.Name);

                using (IOutputRaster<IntPixel> outputRaster = Model.Core.CreateRaster<IntPixel>(treepath, Model.Core.Landscape.Dimensions))
                {
                    IntPixel pixel = outputRaster.BufferPixel;
                    foreach (Site site in Model.Core.Landscape.AllSites)
                    {
                        int x = site.Location.Column - 1;
                        int y = site.Location.Row - 1;

                        if (site.IsActive)
                            pixel.MapCode.Value = seedingData.seedDispersal[s][x][y];
                        else
                            pixel.MapCode.Value = 0;

                        outputRaster.WriteBufferPixel();
                    }
                }

            }

        }

        //---------------------------------------------------------------------

        private string MakeSpeciesSeednumberMapName(string species)
        {
            string mapName = "outputs/density/{species}-SeedNumber-{timestep}.img";
            return SpeciesMapNames.ReplaceTemplateVars(mapName,
                                                       species,
                                                       Model.Core.CurrentTime);
        }


        //---------------------------------------------------------------------


        //---------------------------------------------------------------------
        public static class SpeciesMapNames
        {
            public const string SpeciesVar = "species";
            public const string TimestepVar = "timestep";

            private static IDictionary<string, bool> knownVars;
            private static IDictionary<string, string> varValues;

            //---------------------------------------------------------------------

            static SpeciesMapNames()
            {
                knownVars = new Dictionary<string, bool>();
                knownVars[SpeciesVar] = true;
                knownVars[TimestepVar] = true;

                varValues = new Dictionary<string, string>();
            }

            //---------------------------------------------------------------------

            public static void CheckTemplateVars(string template)
            {
                OutputPath.CheckTemplateVars(template, knownVars);
            }

            //---------------------------------------------------------------------

            public static string ReplaceTemplateVars(string template,
                                                     string species,
                                                     int timestep)
            {
                varValues[SpeciesVar] = species;
                varValues[TimestepVar] = timestep.ToString();
                return OutputPath.ReplaceTemplateVars(template, varValues);
            }
        }

        //---------------------------------------------------------------------

        public class IntPixel : Pixel
        {
            public Band<int> MapCode = "The numeric code for each raster cell";

            public IntPixel()
            {
                SetBands(MapCode);
            }
        }
    }
}
