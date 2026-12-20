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
    /// Width characteristic of a vehicle.
    /// </summary>
    [XmlType("WidthCharacteristic", Namespace = "http://datex2.eu/schema/3/common")]
    public class WidthCharacteristic(ComparisonOperator  ComparisonOperator,
                                     Meter               VehicleWidth,
                                     XElement?           WidthCharacteristicExtension   = null)
    {

        #region Properties

        /// <summary>
        /// The operator to be used in the vehicle characteristic comparison operation.
        /// </summary>
        [XmlElement("comparisonOperator",             Namespace = "http://datex2.eu/schema/3/common")]
        public ComparisonOperator  ComparisonOperator              { get; } = ComparisonOperator;

        /// <summary>
        /// The maximum width of an individual vehicle, including any features embedded or fixed on it, in metres.
        /// </summary>
        [XmlElement("vehicleWidth",                   Namespace = "http://datex2.eu/schema/3/common")]
        public Meter               VehicleWidth                    { get; } = VehicleWidth;

        /// <summary>
        /// Optional extension element for additional width characteristic information.
        /// </summary>
        [XmlElement("_widthCharacteristicExtension",  Namespace = "http://datex2.eu/schema/3/common")]
        public XElement?           WidthCharacteristicExtension    { get; } = WidthCharacteristicExtension;

        #endregion


        #region TryParseXML(XML, out WidthCharacteristic, out ErrorResponse)

        /// <summary>
        /// Try to parse the given XML representation of a WidthCharacteristic.
        /// </summary>
        /// <param name="XML">The XML to be parsed.</param>
        /// <param name="WidthCharacteristic">The parsed WidthCharacteristic.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryParseXML(XElement                                       XML,
                                          [NotNullWhen(true)]  out WidthCharacteristic?  WidthCharacteristic,
                                          [NotNullWhen(false)] out String?               ErrorResponse)
        {

            WidthCharacteristic = null;

            if (!XML.TryParseMandatoryValue(DatexIINS.Common + "comparisonOperator",
                                            "comparison operator",
                                            Common.ComparisonOperator.TryParse,
                                            out ComparisonOperator comparisonOperator,
                                            out ErrorResponse) ||
                !XML.TryParseMandatoryValue(DatexIINS.Common + "vehicleWidth",
                                            "vehicle width",
                                            DatexIIXMLExtensions.TryParseMeter,
                                            out Meter measure,
                                            out ErrorResponse))
            {
                return false;
            }

            WidthCharacteristic = new WidthCharacteristic(
                                       comparisonOperator,
                                                         measure,
                                       XML.Element(DatexIINS.Common + "_widthCharacteristicExtension")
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

            => new (XMLName ?? DatexIINS.Common + "widthCharacteristic",

                   new XElement(DatexIINS.Common + "comparisonOperator",   ComparisonOperator.ToString()),
                   new XElement(DatexIINS.Common + "vehicleWidth",          VehicleWidth.m),

                   WidthCharacteristicExtension is not null
                       ? WidthCharacteristicExtension.ToExtensionXML(DatexIINS.Common + "_widthCharacteristicExtension")
                       : null

               );

        #endregion

    }

}
