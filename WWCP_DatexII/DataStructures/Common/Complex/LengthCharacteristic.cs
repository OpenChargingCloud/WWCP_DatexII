/*
 * Copyright (c) 2014-2025 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of WWCP DatexII <https://github.com/OpenChargingCloud/WWCP_DatexII>
 *
 * Licensed under the Affero GPL license, Version 3.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.gnu.org/licenses/agpl.html
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using System.Xml.Linq;
using System.Xml.Serialization;
using System.Diagnostics.CodeAnalysis;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.MetrologicalCBOR;

#endregion

namespace cloud.charging.open.protocols.DatexII.v3.Common
{

    /// <summary>
    /// Length characteristic of a vehicle.
    /// </summary>
    [XmlType("LengthCharacteristic", Namespace = "http://datex2.eu/schema/3/common")]
    public class LengthCharacteristic(ComparisonOperator  ComparisonOperator,
                                      Meter               VehicleLength,
                                      XElement?           LengthCharacteristicExtension   = null)
    {

        #region Properties

        /// <summary>
        /// The operator to be used in the vehicle characteristic comparison operation.
        /// </summary>
        [XmlElement("comparisonOperator",  Namespace = "http://datex2.eu/schema/3/common")]
        public ComparisonOperator  ComparisonOperator               { get; } = ComparisonOperator;

        /// <summary>
        /// The overall distance between the front and back of an individual vehicle, including the length of any trailers, couplings, embedded features etc.
        /// </summary>
        [XmlElement("vehicleLength",       Namespace = "http://datex2.eu/schema/3/common")]
        public Meter               VehicleLength                    { get; } = VehicleLength;

        /// <summary>
        /// Optional extension element for additional length characteristic information.
        /// </summary>
        [XmlElement("_lengthCharacteristicExtension", Namespace = "http://datex2.eu/schema/3/common")]
        public XElement?           LengthCharacteristicExtension    { get; } = LengthCharacteristicExtension;

        #endregion


        #region TryParseXML(XML, out LengthCharacteristic, out ErrorResponse)

        /// <summary>
        /// Try to parse the given XML representation of a LengthCharacteristic.
        /// </summary>
        /// <param name="XML">The XML to be parsed.</param>
        /// <param name="LengthCharacteristic">The parsed LengthCharacteristic.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryParseXML(XElement                                       XML,
                                          [NotNullWhen(true)]  out LengthCharacteristic?  LengthCharacteristic,
                                          [NotNullWhen(false)] out String?               ErrorResponse)
        {

            LengthCharacteristic = null;

            if (!XML.TryParseMandatoryValue(DatexIINS.Common + "comparisonOperator",
                                            "comparison operator",
                                            Common.ComparisonOperator.TryParse,
                                            out ComparisonOperator comparisonOperator,
                                            out ErrorResponse) ||
                !XML.TryParseMandatoryValue(DatexIINS.Common + "vehicleLength",
                                            "vehicle length",
                                            DatexIIXMLExtensions.TryParseMeter,
                                            out Meter measure,
                                            out ErrorResponse))
            {
                return false;
            }

            LengthCharacteristic = new LengthCharacteristic(
                                        comparisonOperator,
                                                          measure,
                                        XML.Element(DatexIINS.Common + "_lengthCharacteristicExtension")
                                    );

            return true;

        }

        #endregion


        #region ToXML(XMLName = null)

        /// <summary>
        /// Return an XML representation of this object.
        /// </summary>
        /// <param name="XMLName">An alternative XML element name.</param>
        public XElement ToXML(XName? XMLName = null)

            => new (XMLName ?? DatexIINS.Common + "lengthCharacteristic",

                   new XElement(DatexIINS.Common + "comparisonOperator",   ComparisonOperator.ToString()),
                   new XElement(DatexIINS.Common + "vehicleLength",          VehicleLength.m),

                   LengthCharacteristicExtension is not null
                       ? LengthCharacteristicExtension.ToExtensionXML(DatexIINS.Common + "_lengthCharacteristicExtension")
                       : null

               );

        #endregion

    }

}
