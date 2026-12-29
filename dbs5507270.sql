-- phpMyAdmin SQL Dump
-- version 4.9.11
-- https://www.phpmyadmin.net/
--
-- Host: database-5006656454.webspace-host.com
-- Erstellungszeit: 29. Dez 2026 um 14:28
-- Server-Version: 11.8.10-MariaDB-log
-- PHP-Version: 7.4.33

SET SQL_MODE = "NO_AUTO_VALUE_ON_ZERO";
SET AUTOCOMMIT = 0;
START TRANSACTION;
SET time_zone = "+00:00";


/*!40101 SET @OLD_CHARACTER_SET_CLIENT=@@CHARACTER_SET_CLIENT */;
/*!40101 SET @OLD_CHARACTER_SET_RESULTS=@@CHARACTER_SET_RESULTS */;
/*!40101 SET @OLD_COLLATION_CONNECTION=@@COLLATION_CONNECTION */;
/*!40101 SET NAMES utf8mb4 */;

--
-- Datenbank: `dbs5507270`
--

-- --------------------------------------------------------

--
-- Tabellenstruktur für Tabelle `accounts`
--

CREATE TABLE `accounts` (
  `id` int(11) NOT NULL,
  `app_status` longtext NOT NULL,
  `app_version` text NOT NULL,
  `user_name` longtext NOT NULL,
  `user_id` longtext NOT NULL,
  `user_mega_id` longtext NOT NULL,
  `user_mega_serial` longtext NOT NULL,
  `user_infos` longtext NOT NULL,
  `user_hardware_id` longtext NOT NULL,
  `user_pass` longtext NOT NULL,
  `user_ip` mediumtext NOT NULL,
  `user_email` longtext NOT NULL,
  `created_on` longtext NOT NULL,
  `last_update` longtext NOT NULL,
  `user_activated` mediumtext NOT NULL,
  `pass_reset_token` mediumtext NOT NULL,
  `pass_reset_expires` datetime NOT NULL,
  `api_key` longtext NOT NULL,
  `user_active_link` longtext NOT NULL,
  `controller_activated` longtext NOT NULL,
  `user_qr_token` longtext NOT NULL,
  `user_country` text NOT NULL,
  `user_board_type` int(11) NOT NULL,
  `user_language` text NOT NULL,
  `otp_secret` text NOT NULL,
  `otp_created` text NOT NULL,
  `otp_key` text NOT NULL,
  `otp_user_name` text NOT NULL,
  `hardware_logedIn` text NOT NULL,
  `beta_enabled` text NOT NULL,
  `user_avg` varchar(32) NOT NULL,
  `user_mpr` varchar(32) NOT NULL,
  `user_ppd` varchar(32) NOT NULL,
  `user_ppr` varchar(32) NOT NULL,
  `show_in_public_lobby` text NOT NULL,
  `user_qr_expires` datetime DEFAULT NULL,
  `user_qr_used` datetime DEFAULT NULL
) ENGINE=InnoDB DEFAULT CHARSET=latin1 COLLATE=latin1_general_ci ROW_FORMAT=DYNAMIC;

--
-- Daten für Tabelle `accounts`
--

INSERT INTO `accounts` (`id`, `app_status`, `app_version`, `user_name`, `user_id`, `user_mega_id`, `user_mega_serial`, `user_infos`, `user_hardware_id`, `user_pass`, `user_ip`, `user_email`, `created_on`, `last_update`, `user_activated`, `pass_reset_token`, `pass_reset_expires`, `api_key`, `user_active_link`, `controller_activated`, `user_qr_token`, `user_country`, `user_board_type`, `user_language`, `otp_secret`, `otp_created`, `otp_key`, `otp_user_name`, `hardware_logedIn`, `beta_enabled`, `user_avg`, `user_mpr`, `user_ppd`, `user_ppr`, `show_in_public_lobby`, `user_qr_expires`, `user_qr_used`) VALUES
(27, '0', '', 'Tom', '3f0b4a35-282e-46d0-bf80-bd1e5ec05db2', '6E756E6B776F00060Bt', '', '', 'c9da0003-0008-dad8-0500-0d5705006168', 'EN3igRK/uHJoIfpefHenPhTJIwqifyNMFO2es72RoorBFjm/tkHVNg+5DRhu1632', '', 'info@freaktech.at', '2022-11-21 19:00:22', '2022-11-21 19:00:22', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '', 0, '', '', '', '', '', '', '', '', '', '', '', 'false', NULL, NULL),
(28, '0', '', 'Iron', '938f525a-c70e-4e3b-b729-89eea1bdec8a', '6E756E6B776F00060B', 'D4EC940D-5BC4-4E38-9AFC-A0668EECBB65', '', 'c9da0003-0008-dad8-0500-0d5705006168', '$2y$12$Ji8BMIoKzDcRguXkUg0r/.MaAfMfUrniMAEvr1XOPIfFFHtEPbUH.', '', 'michahome90@hotmail.com', '2022-11-22 21:32:00', '2026-10-30 22:05:09', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '49', 0, '49', '', '', '', '', '', '', '', '', '', '', 'true', NULL, NULL),
(29, '0', '', 'Tommy', '9e6f6b0c-4af7-4480-8fbc-12903c75cb3a', 'C049EFCF28D8', '6C7A65A6-A8EC-4AD5-A76E-FE592AEE98A1', '', 'c9da0003-0008-dad8-0500-0d5705006168', 'EN3igRK/uHJoIfpefHenPhTJIwqifyNMFO2es72RoorBFjm/tkHVNg+5DRhu1632', '', 'jfdsjdsfdsj@abc.de', '2023-01-08 11:51:49', '2023-01-08 11:51:49', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '49', 0, '49', '', '', '', '', '', '', '', '', '', '', 'false', NULL, NULL),
(30, '0', '', 'Lippi', 'a2fef28f-e442-492c-becd-ad5deb41167a', '', '', '[]', '2cc40003-0008-a106-0500-c8dc06000100', '3NPXfRMySe8Il3K1125tOEcMZgvXWq8ZghAquCu2BBfEVGJi22XDeFnkG5nNFtJz', '', 'sebastian_lippmann@web.de', '2023-02-11 22:13:26', '2026-09-25 16:33:54', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '49', 0, '49', '', '', '', '', '', '', '', '', '', '', 'false', NULL, NULL),
(31, '0', '0', 'Markus', '47657e1e-07ea-49fa-b14c-8bd4e08e058e', '0', '0', '[]', '0', 'EN3igRK/uHJoIfpefHenPhTJIwqifyNMFO2es72RoorBFjm/tkHVNg+5DRhu1632', '', '', '', '', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '', 0, '', '', '', '', '', '', '', '', '', '', '', 'false', NULL, NULL),
(32, '0', '0', 'Sascha', 'AEEA0847-A62A-483E-989E-5CD0DF3FA3BE', '0', '0', '[]', '0', 'EN3igRK/uHJoIfpefHenPhTJIwqifyNMFO2es72RoorBFjm/tkHVNg+5DRhu1632', '', '', '', '', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '', 0, '', '', '', '', '', '', '', '', '', '', '', 'false', NULL, NULL),
(35, '', '', 'Thor', 'de7873ce-b64b-4ce1-ba6f-58bc9d672c42', '', '', '', '', '$2y$12$xRZQ4ujR.nPgJHGcjz.HAesHsn2HHYp/10.Au1nwadH9XF4dXaIEq', '', 'info@nextdartexperience.com', '', '2026-12-06 13:29:13', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '', 0, '', '', '', '', '', '', '', '', '', '', '', 'false', NULL, NULL),
(36, '', '', 'Heiko', '41208687-408E-4D7A-9F83-5016430F2B94', '', '', '', '', 'EN3igRK/uHJoIfpefHenPhTJIwqifyNMFO2es72RoorBFjm/tkHVNg+5DRhu1632', '', '', '', '', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '', 0, '', '', '', '', '', '', '', '', '', '', '', 'false', NULL, NULL),
(37, '0', '', 'Miche', 'f039ee0a-9bb1-417f-88cb-187b6ffbf0ad', '294ae026035e417594a30f1ad28245e2', '', '[]', 'b3a00003-0008-7861-0500-ef5f0500896e', 'EN3igRK/uHJoIfpefHenPhTJIwqifyNMFO2es72RoorBFjm/tkHVNg+5DRhu1632', '', 'michel2.riske@hotmail.com', '2024-08-17 22:36:13', '2024-08-17 22:36:13', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '49', 0, '49', '', '', '', '', '', '', '', '', '', '', 'false', NULL, NULL),
(41, '0', '', 'mightymaik', 'c834b5c0-e7c1-499f-837f-b347978ac36b', '6E756E6B776F001206', '', '[]', '82880003-0005-9d46-0500-32b906000100', '$2y$12$X4LcIAARPZTmRxMSxL9XkODeTdTfp93QXJ31Y69mffW4xI2IHEnkm', '', 'maikgesche@gmx.de', '2025-12-12 17:08:10', '2026-11-12 14:30:25', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '49', 0, '49', '', '', '', '', '', '', '', '', '', '', 'false', NULL, NULL),
(43, '0', '', 'chad27', 'ad64db22-a753-452b-9b74-b02aa6e53b3e', '585536464848108487', '', '[]', '42b40003-0008-9058-0500-e44306000100', 'a4JTJ+8opQsM5OvQtUena2CoASC3j6vK0yS1MCqmb/7wUkqyWKOmrO6ZecT13eUI', '', 'chadwickroth93@gmail.com', '2026-01-21 19:13:07', '2026-01-21 19:13:07', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '49', 0, '49', '', '', '', '', '', '', '', '', '', '', 'true', NULL, NULL),
(45, '0', '', 'michel', 'd47950c4-9533-4693-b3ba-f1802b4ec4b8', '6E756E6B776F00xxx', '', '[]', '0cf40003-0003-4a7e-0500-5c590500ff5d', '$2y$12$jCY2pXODj4b3d2yMGqqS8eOHHYZMS2xLBQk35gMwZ8Lb2NNWYOoeq', '', 'michel.riske@hotmail.com', '2026-09-24 21:37:06', '2026-09-29 19:23:59', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '49', 0, '49', '', '', '', '', '', '', '', '', '', '', 'false', NULL, NULL),
(49, '0', '', 'micha', '73da00db-33e4-4d39-80dc-aae161ad6a4f', '******', '', '[]', '88a40003-0005-9570-0600-01000400790e', '$2y$12$gFZHfv9zRfTGy6Znunj5iuczofDc6W1mqtE.I1Ep7rmD2xGLgmiXa', '', 'michael_geisel@web.de', '2026-11-01 15:49:23', '2026-11-01 15:49:23', 'true', '', '0000-00-00 00:00:00', '', '', '', '', '49', 0, '49', '', '', '', '', '', '', '', '', '', '', '', NULL, NULL);

-- --------------------------------------------------------

--
-- Tabellenstruktur für Tabelle `boards`
--

CREATE TABLE `boards` (
  `id` varchar(64) NOT NULL,
  `key_hash` char(64) NOT NULL,
  `enabled` tinyint(1) NOT NULL DEFAULT 1,
  `multiplayer_enabled` tinyint(1) NOT NULL DEFAULT 0,
  `streaming_enabled` tinyint(1) NOT NULL DEFAULT 0,
  `stream_camera_count` tinyint(3) UNSIGNED NOT NULL DEFAULT 2
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb3 COLLATE=utf8mb3_general_ci;

--
-- Daten für Tabelle `boards`
--

INSERT INTO `boards` (`id`, `key_hash`, `enabled`, `multiplayer_enabled`, `streaming_enabled`, `stream_camera_count`) VALUES
('DART001', '7ed04cbae64b668ae42ca79f69c3f20f2b5a8dcbecfd3ade68e1d8c41621fb16', 1, 1, 1, 2),
('DART002', 'bc20558e557045d94a12e673d957e53cb3f9979d5434e7118a21190642ab4b89', 1, 1, 1, 2),
('DART003', '440cb0fcad1a31f3ef2602266b0b0a8f2fcbae8e9ef6f950cddb30ff7b588455', 1, 0, 0, 2),
('GT4J7TX2', '42ae47b6e754c440bf4e959e94ea9ad6c7dfa639d0f3f0c84b35e173ff8adbe3', 1, 1, 1, 2);

--
-- Indizes der exportierten Tabellen
--

--
-- Indizes für die Tabelle `accounts`
--
ALTER TABLE `accounts`
  ADD PRIMARY KEY (`id`);

--
-- Indizes für die Tabelle `boards`
--
ALTER TABLE `boards`
  ADD PRIMARY KEY (`id`),
  ADD UNIQUE KEY `key_hash` (`key_hash`);

--
-- AUTO_INCREMENT für exportierte Tabellen
--

--
-- AUTO_INCREMENT für Tabelle `accounts`
--
ALTER TABLE `accounts`
  MODIFY `id` int(11) NOT NULL AUTO_INCREMENT, AUTO_INCREMENT=50;
COMMIT;

/*!40101 SET CHARACTER_SET_CLIENT=@OLD_CHARACTER_SET_CLIENT */;
/*!40101 SET CHARACTER_SET_RESULTS=@OLD_CHARACTER_SET_RESULTS */;
/*!40101 SET COLLATION_CONNECTION=@OLD_COLLATION_CONNECTION */;
